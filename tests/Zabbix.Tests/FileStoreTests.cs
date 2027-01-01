// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>The file store: what a restart, a crash, a torn commit and damage leave of its segment files.</summary>
public sealed class FileStoreTests : IDisposable
{
    private const int Signature = 8;
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"zbx-files-{Guid.NewGuid():N}");
    private readonly FakeLogCollector _logs = new();
    private readonly ILoggerFactory _loggers;

    public FileStoreTests() => _loggers = LoggerFactory.Create(logging => logging.AddProvider(new FakeLoggerProvider(_logs)));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _loggers.Dispose();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private static ZabbixValue Value(int i, int length = 0) => new("web01", $"cpu[{i}]", i.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(length, '0'), DateTimeOffset.UnixEpoch.AddSeconds(i));

    private ZabbixFileStore Open(long segmentSize = ZabbixFileStore.DefaultSegmentSize, ZabbixStorePolicy<ZabbixValue>? policy = null)
        => new(_directory, (policy ?? new ZabbixStorePolicy<ZabbixValue>()) with { Name = "files" }, _loggers, time: null, meters: null, segmentSize);

    private string[] Segments() => [.. Directory.GetFiles(Path.Combine(_directory), "*.segment", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static async Task<List<ZabbixStoreEntry<ZabbixValue>>> LeaseAllAsync(ZabbixStore<ZabbixValue> store)
    {
        var leased = new List<ZabbixStoreEntry<ZabbixValue>>();
        do
        {
            while (store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry)) leased.Add(entry);
        }
        while (await store.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct));
        return leased;
    }

    private static List<int> Numbers(IEnumerable<ZabbixStoreEntry<ZabbixValue>> entries) => [.. entries.Select(entry => int.Parse(entry.Record.Value, System.Globalization.CultureInfo.InvariantCulture))];

    [Fact]
    public async Task A_value_comes_back_after_a_restart_as_it_was_stored()
    {
        ZabbixValue[] values =
        [
            new("höst-01", "vfs.fs.size[/data,\"a b\"]", "42.5", new DateTimeOffset(2026, 12, 22, 1, 2, 3, TimeSpan.Zero).AddTicks(1234567)),
            new ZabbixValue("web01", "log[/var/log/app.log]", "Ж line\n\0", DateTimeOffset.UnixEpoch)
            {
                Log = new ZabbixLogDetails { Timestamp = DateTimeOffset.UnixEpoch.AddDays(1), Source = "app", Severity = 4, EventId = 7, LastLogSize = 123456789012, ModifiedTime = DateTimeOffset.UnixEpoch.AddDays(2) },
            },
            new ZabbixValue("web01", "eventlog[System]", string.Empty, DateTimeOffset.UnixEpoch) { Log = new ZabbixLogDetails { EventId = 0 } },
            new ZabbixValue("web01", "net.if.in[eth9]", "No such interface", DateTimeOffset.UnixEpoch) { IsSupported = false },
        ];
        await using (ZabbixFileStore store = Open())
        {
            foreach (ZabbixValue value in values) await store.WriteAsync(value, Ct);
        }

        await using ZabbixFileStore again = Open();

        Assert.Equal(values, (await LeaseAllAsync(again)).Select(entry => entry.Record));
        Assert.Empty(_logs.GetSnapshot());
    }

    // Random writes, leases, releases, acknowledgements and restarts, against a list that does the same: whatever their order,
    // the store hands out what the list holds, oldest first, once until it is released or the store restarts.
#pragma warning disable CA5394 // a seeded sequence that repeats is what the test needs
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    public async Task Whatever_the_order_of_operations_the_store_holds_what_a_list_would(bool hybrid, int seed)
    {
        var random = new Random(seed);
        var held = new List<int>();                                                     // written and not acknowledged, oldest first
        var sequences = new List<long>();                                               // of the leased ones, which are the first of them
        int written = 0;
        // Segments of several index entries and memory for a few dozen records, so files, spills and saves all take part.
        ZabbixStore<ZabbixValue> OpenOne()
        {
            var policy = new ZabbixStorePolicy<ZabbixValue> { MaxItems = null, MemoryBufferSize = hybrid ? 40_000 : null };
            ZabbixFileStore files = Open(segmentSize: 300_000, policy);
            return hybrid ? new ZabbixHybridStore<ZabbixValue>(files) : files;
        }

        ZabbixStore<ZabbixValue> store = OpenOne();
        try
        {
            for (int step = 0; step < 600; step++)
            {
                switch (random.Next(20))
                {
                    case < 8:
                        for (int i = random.Next(1, 25); i > 0; i--)
                        {
                            await store.WriteAsync(Value(++written, random.Next(3_000)), Ct).AsTask().WaitAsync(Guard, Ct);
                            held.Add(written);
                        }
                        break;
                    case < 13:
                        for (int i = random.Next(1, 40); i > 0 && sequences.Count < held.Count; i--)
                        {
                            Assert.True(await store.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct));
                            Assert.True(store.TryPeek(out ZabbixStoreEntry<ZabbixValue> peeked));
                            Assert.True(store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry));
                            Assert.Equal(peeked, entry);
                            Assert.Equal(held[sequences.Count], int.Parse(entry.Record.Value, System.Globalization.CultureInfo.InvariantCulture));
                            Assert.True(sequences.Count == 0 || entry.Sequence > sequences[^1]);
                            sequences.Add(entry.Sequence);
                        }
                        break;
                    case < 16 when sequences.Count > 0:
                        int taken = random.Next(sequences.Count) + 1;
                        store.Acknowledge(sequences[taken - 1]);
                        held.RemoveRange(0, taken);
                        sequences.RemoveRange(0, taken);
                        break;
                    case < 19 when sequences.Count > 0:
                        int kept = random.Next(sequences.Count);
                        store.Release(kept == 0 ? sequences[0] - 1 : sequences[kept - 1]);
                        sequences.RemoveRange(kept, sequences.Count - kept);
                        break;
                    case 19:
                        await store.DisposeAsync();
                        store = OpenOne();
                        sequences.Clear();
                        break;
                }
            }
            await store.DisposeAsync();
            store = OpenOne();
            Assert.Equal(held, Numbers(await LeaseAllAsync(store)));
        }
        finally
        {
            await store.DisposeAsync();
        }
    }
#pragma warning restore CA5394

    [Fact]
    public async Task What_was_acknowledged_stays_gone_and_the_sequence_goes_on()
    {
        await using (ZabbixFileStore store = Open())
        {
            for (int i = 1; i <= 10; i++) await store.WriteAsync(Value(i), Ct);
            Assert.Equal(10, (await LeaseAllAsync(store)).Count);
            store.Acknowledge(4);
        }
        await using (ZabbixFileStore store = Open())
        {
            List<ZabbixStoreEntry<ZabbixValue>> left = await LeaseAllAsync(store);
            Assert.Equal([5, 6, 7, 8, 9, 10], Numbers(left));
            Assert.Equal(Enumerable.Range(5, 6).Select(i => (long)i), left.Select(entry => entry.Sequence));
            Assert.Equal(6, store.Count);
            store.Acknowledge(10);
        }

        await using ZabbixFileStore empty = Open();                                          // nothing left, and still no sequence given twice
        await empty.WriteAsync(Value(11), Ct);
        ZabbixStoreEntry<ZabbixValue> next = Assert.Single(await LeaseAllAsync(empty));
        Assert.Equal(11, next.Sequence);
    }

    [Fact]
    public async Task A_segment_is_deleted_once_all_of_it_is_acknowledged()
    {
        await using ZabbixFileStore store = Open(segmentSize: 1024);
        for (int i = 1; i <= 200; i++) await store.WriteAsync(Value(i), Ct);
        int before = Segments().Length;
        Assert.True(before > 5);

        List<ZabbixStoreEntry<ZabbixValue>> leased = await LeaseAllAsync(store);
        Assert.Equal(Enumerable.Range(1, 200), Numbers(leased));
        store.Acknowledge(100);
        await store.FlushAsync();
        Assert.InRange(Segments().Length, 2, before - 2);
        store.Acknowledge(200);
        await store.FlushAsync();

        Assert.Single(Segments());                                                           // the newest stays, for the next commit
    }

    [Fact]
    public async Task A_backlog_over_many_segments_is_read_in_order_after_a_restart()
    {
        const int count = 5000;
        await using (ZabbixFileStore store = Open(segmentSize: 16 * 1024))
        {
            for (int i = 1; i <= count; i++) Assert.True(store.TryWrite(Value(i)));
        }

        await using ZabbixFileStore again = Open(segmentSize: 16 * 1024);

        Assert.Equal(Enumerable.Range(1, count), Numbers(await LeaseAllAsync(again)));
    }

    [Fact]
    public async Task A_value_larger_than_a_segment_and_the_read_window_is_kept()
    {
        await using (ZabbixFileStore store = Open(segmentSize: 1024))
        {
            await store.WriteAsync(Value(1), Ct);
            await store.WriteAsync(Value(2, length: 1_000_000), Ct);
            await store.WriteAsync(Value(3), Ct);
        }

        await using ZabbixFileStore again = Open(segmentSize: 1024);

        List<ZabbixStoreEntry<ZabbixValue>> left = await LeaseAllAsync(again);
        Assert.Equal([1, 2, 3], Numbers(left));
        Assert.Equal(1_000_000, left[1].Record.Value.Length);
    }

    [Fact]
    public async Task What_the_cap_shed_behind_a_leased_page_stays_gone_after_a_restart()
    {
        var policy = new ZabbixStorePolicy<ZabbixValue> { MaxItems = 5 };
        await using (ZabbixFileStore store = Open(policy: policy))
        {
            for (int i = 1; i <= 5; i++) await store.WriteAsync(Value(i), Ct);
            Assert.True(store.TryLease(out _));                                              // 1 is in flight, so 2 and 3 are the oldest to shed
            for (int i = 6; i <= 7; i++) await store.WriteAsync(Value(i), Ct);
            await store.FlushAsync();
        }

        await using ZabbixFileStore again = Open(policy: policy);

        Assert.Equal([1, 4, 5, 6, 7], Numbers(await LeaseAllAsync(again)));
        Assert.Equal(5, again.Count);
    }

    /// <summary>A crash in the middle of a commit, at every byte of it: what was committed before is whole, and the next commit too.</summary>
    [Fact]
    public async Task A_commit_cut_short_at_any_byte_leaves_the_ones_before_it()
    {
        await using (ZabbixFileStore store = Open())
        {
            await store.WriteAsync(Value(1), Ct);
            await store.WriteAsync(Value(2), Ct);
        }
        string path = Assert.Single(Segments());
        byte[] whole = await File.ReadAllBytesAsync(path, Ct);
        int first = Signature + 8 + BinaryPrimitives.ReadInt32LittleEndian(whole.AsSpan(Signature));

        for (int cut = 0; cut < whole.Length; cut++)
        {
            await File.WriteAllBytesAsync(path, whole[..cut], Ct);
            await using (ZabbixFileStore store = Open())
            {
                int kept = cut < first ? 0 : 1;
                Assert.Equal(kept, (await LeaseAllAsync(store)).Count);
                store.Release(0);
                await store.WriteAsync(Value(3), Ct);
            }
            await using ZabbixFileStore again = Open();
            Assert.Equal(cut < first ? [3] : [1, 3], Numbers(await LeaseAllAsync(again)));
        }
    }

    /// <summary>A power cut can leave a file longer than what reached the disk, its end zeros.</summary>
    [Fact]
    public async Task Zeros_and_garbage_after_the_last_commit_are_dropped_and_logged()
    {
        await using (ZabbixFileStore store = Open()) await store.WriteAsync(Value(1), Ct);
        string path = Assert.Single(Segments());
        byte[] whole = await File.ReadAllBytesAsync(path, Ct);
        foreach (byte[] tail in new[] { new byte[4096], [.. Enumerable.Repeat((byte)0xFF, 100)], [40, 0, 0, 0, 1, 2, 3, 4, .. new byte[40]] })
        {
            _logs.Clear();
            await File.WriteAllBytesAsync(path, [.. whole, .. tail], Ct);

            await using ZabbixFileStore store = Open();

            Assert.Equal([1], Numbers(await LeaseAllAsync(store)));
            FakeLogRecord warning = Assert.Single(_logs.GetSnapshot());
            Assert.Equal(2001, warning.Id.Id);
        }
    }

    [Fact]
    public async Task A_damaged_commit_costs_its_own_values_and_no_others()
    {
        await using (ZabbixFileStore store = Open())
        {
            for (int i = 1; i <= 3; i++) await store.WriteAsync(Value(i), Ct);
        }
        string path = Assert.Single(Segments());
        byte[] bytes = await File.ReadAllBytesAsync(path, Ct);
        int second = Signature + 8 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Signature));
        bytes[second + 30] ^= 0x10;
        await File.WriteAllBytesAsync(path, bytes, Ct);

        await using ZabbixFileStore again = Open();

        Assert.Equal([1, 3], Numbers(await LeaseAllAsync(again)));
        Assert.True(Assert.Single(_logs.GetSnapshot()).Id.Id == 2001);
        Assert.Equal(2, again.Count);
        again.Acknowledge(long.MaxValue);
        Assert.Equal(0, again.Count);
    }

    [Fact]
    public async Task A_commit_longer_than_a_segment_does_not_start_a_file_over_one_that_holds_only_removals()
    {
        await using (ZabbixFileStore store = Open(segmentSize: 1024))
        {
            for (int i = 1; i <= 50; i++) await store.WriteAsync(Value(i), Ct);
        }
        // What a process that ended between starting a file and its first commit leaves.
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(Segments()[0])!, $"{51:D19}.segment"), [], Ct);
        await using (ZabbixFileStore store = Open(segmentSize: 1024))
        {
            Assert.Equal(50, (await LeaseAllAsync(store)).Count);
            store.Acknowledge(49);                                                           // written to the new file, which holds no value
            await store.FlushAsync();
            await store.WriteAsync(Value(51, length: 5000), Ct);
            await store.WriteAsync(Value(52), Ct);
        }

        await using ZabbixFileStore again = Open(segmentSize: 1024);

        Assert.Equal([50, 51, 52], Numbers(await LeaseAllAsync(again)));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(4096)]
    public async Task A_newest_file_a_power_cut_left_as_zeros_is_started_again(int length)
    {
        await using (ZabbixFileStore store = Open())
        {
            for (int i = 1; i <= 3; i++) await store.WriteAsync(Value(i), Ct);
        }
        // Its length reached the disk and its bytes didn't.
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(Segments()[0])!, $"{4:D19}.segment"), new byte[length], Ct);

        await using (ZabbixFileStore store = Open())
        {
            await store.WriteAsync(Value(4), Ct);
        }
        await using ZabbixFileStore again = Open();

        Assert.Equal([1, 2, 3, 4], Numbers(await LeaseAllAsync(again)));
    }

    [Fact]
    public async Task A_file_that_is_not_a_segment_of_this_version_is_left_alone()
    {
        await using (ZabbixFileStore store = Open()) await store.WriteAsync(Value(1), Ct);
        string path = Assert.Single(Segments());
        byte[] later = await File.ReadAllBytesAsync(path, Ct);
        later[Signature - 1] = 2;                                                            // a later version's
        await File.WriteAllBytesAsync(path, later, Ct);

        await using (ZabbixFileStore store = Open()) await Assert.ThrowsAsync<InvalidDataException>(async () => await store.WriteAsync(Value(2), Ct));

        Assert.Equal(later, await File.ReadAllBytesAsync(path, Ct));
    }

    [Fact]
    public async Task A_second_store_on_the_same_directory_is_refused_until_the_first_is_disposed()
    {
        ZabbixFileStore first = Open();
        await first.WriteAsync(Value(1), Ct);
        await using ZabbixFileStore second = Open();

        await Assert.ThrowsAnyAsync<IOException>(async () => await second.WriteAsync(Value(2), Ct));
        await first.DisposeAsync();

        await second.WriteAsync(Value(2), Ct);                                               // the next use tries again
        Assert.Equal([1, 2], Numbers(await LeaseAllAsync(second)));
    }

    [Fact]
    public async Task Stores_with_names_that_fold_alike_share_a_directory_and_no_file()
    {
        await using var dash = new ZabbixFileStore(_directory, new ZabbixStorePolicy<ZabbixValue> { Name = "a-b" });
        await using var underscore = new ZabbixFileStore(_directory, new ZabbixStorePolicy<ZabbixValue> { Name = "a_b" });

        await dash.WriteAsync(Value(1), Ct);
        await underscore.WriteAsync(Value(2), Ct);

        Assert.NotEqual(dash.Location, underscore.Location);
        Assert.Equal([1], Numbers(await LeaseAllAsync(dash)));
    }

    [Fact]
    public async Task Only_the_owner_can_read_the_files_where_the_platform_has_modes()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no file modes.");
            return;
        }
        await using ZabbixFileStore store = Open();
        await store.WriteAsync(Value(1), Ct);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(store.Location));
    }
}
