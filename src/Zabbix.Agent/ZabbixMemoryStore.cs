// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Storage;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Represents an in-memory store: a <see cref="Channel{T}"/> with the policy as its options.
/// <see cref="ZabbixStorePolicy{T}.MaxItems"/> is the bound, <see cref="ZabbixStorePolicy{T}.MemoryBufferSize"/> a second one in bytes that
/// the store keeps itself, and <see cref="ZabbixStorePolicy{T}.FullMode"/> is the
/// channel's own <see cref="BoundedChannelFullMode"/>; a drop is the channel's <c>itemDropped</c> callback, counted.
/// <see cref="BoundedChannelFullMode.DropWrite"/> is the one mode the store sheds itself, over a channel that waits, so a
/// receiver that answers per value (a trapper) learns which value was not kept. No cap means an unbounded channel. The predicates gate the door (<c>Admit</c>, <c>Discard</c>); <c>Discard</c> and
/// <c>MaxAge</c> also filter the way out; each is counted.
/// </summary>
/// <remarks>
/// Entries are stamped with their arrival time at the door and numbered on the way out, so sequences follow the
/// channel's own order. Numbering at the door would let concurrent writers race into the channel with out-of-order
/// sequences, and a Zabbix server that de-duplicates on <c>id &gt; last_id</c> silently drops those values. A record the
/// channel sheds never takes a sequence. <see cref="Acknowledge"/> only counts: a restart loses a lease with everything
/// else in memory. <see cref="Release"/> keeps the entry in the store (the channel gave it up on read), so
/// <see cref="TryLease"/> hands it out again, oldest first, ahead of the channel, with the same sequence.
/// <para>
/// Any number of threads may write to the store at once; one consumer reads it.
/// </para>
/// </remarks>
/// <typeparam name="T">The record.</typeparam>
public sealed class ZabbixMemoryStore<T> : ZabbixStore<T>
{
    private readonly Channel<ZabbixStoreEntry<T>> _channel;
    private readonly ZabbixStorePolicy<T> _policy;                                   // the base's Policy, read on every write
    private readonly List<ZabbixStoreEntry<T>> _leased = [];          // leased and not yet acknowledged, ascending sequence
    private readonly Queue<ZabbixStoreEntry<T>> _released = new();   // released, ahead of the channel: TryLease drains this first
    private readonly Lock _gate = new();
    private readonly Func<T, long>? _sizeOf;                                         // null when no byte limit is set: nothing is measured
    private readonly long _full;
    // A waiting writer's signal, one slot: records left, so there may be room for bytes. The channel signals its own room for records.
    private readonly Channel<bool> _room = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private long _bytes;                                                             // what the channel's records take; Interlocked
    private long _sequence;                                                          // the last sequence handed out; under _gate
    private volatile bool _completed;
    private volatile bool _disposed;

    /// <summary>A store with the default policy: named <c>default</c>, 100,000 records, drop oldest; silent, on the system clock.</summary>
    public ZabbixMemoryStore()
        : this(policy: null, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>A store with <paramref name="policy"/>, silent, on the system clock, counting on a meter of its own.</summary>
    /// <param name="policy">The policy, and the store's name; the defaults when <see langword="null"/>: <c>default</c>, 100,000 records, drop oldest.</param>
    /// <exception cref="ArgumentOutOfRangeException"><c>MaxItems</c> is below 1.</exception>
    public ZabbixMemoryStore(ZabbixStorePolicy<T>? policy)
        : this(policy, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>A store with <paramref name="policy"/>, with the application's logging, clock and meters.</summary>
    /// <param name="policy">The policy, and the store's name; the defaults when <see langword="null"/>: <c>default</c>, 100,000 records, drop oldest.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock a record's age runs on; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the store owns its meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><c>MaxItems</c> is below 1.</exception>
    public ZabbixMemoryStore(ZabbixStorePolicy<T>? policy, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : base(policy, loggers, time, meters)
    {
        _policy = Policy;
        if (_policy.MaxItems is < 1) throw new ArgumentOutOfRangeException(nameof(policy), "MaxItems must be at least 1 when set");
        if (_policy.MemoryBufferSize is long bytes)
        {
            if (bytes < 1) throw new ArgumentOutOfRangeException(nameof(policy), bytes, "MemoryBufferSize must be at least 1 when set.");
            if (_policy.FullMode == BoundedChannelFullMode.DropNewest)
                throw new ArgumentOutOfRangeException(nameof(policy), _policy.FullMode, "A store with a MemoryBufferSize sheds the oldest (DropOldest), refuses the incoming (DropWrite) or waits (Wait).");
            _full = bytes;
            _sizeOf = _policy.GetSizeEstimate();
        }

        // DropWrite sheds the incoming record, and the channel's TryWrite answers true for it as for a kept one: the store
        // sheds it itself over a waiting channel instead, so it knows.
        BoundedChannelFullMode mode = _policy.FullMode == BoundedChannelFullMode.DropWrite ? BoundedChannelFullMode.Wait : _policy.FullMode;
        // The channel calls back only when it sheds, which a waiting channel never does.
        ZabbixStoreDropReason shed = mode == BoundedChannelFullMode.Wait ? ZabbixStoreDropReason.DropWrite : DropReasonOf(mode);
        // SingleReader is a promise: only the consumer reads the channel. The item cap is the channel's to enforce, and
        // nothing sheds for it by reading from a writer's thread; a byte limit under DropOldest does, so it can't promise.
        bool single = _sizeOf is null;
        _channel = _policy.MaxItems is int cap
            ? Channel.CreateBounded<ZabbixStoreEntry<T>>(new BoundedChannelOptions(cap) { FullMode = mode, SingleReader = single }, dropped =>
            {
                Left(dropped);
                Drop(shed);
            })
            : Channel.CreateUnbounded<ZabbixStoreEntry<T>>(new UnboundedChannelOptions { SingleReader = single });
    }

    /// <summary>Records held and not leased: those in the channel, and those released back to it.</summary>
    public override int Count
    {
        get
        {
            lock (_gate) return _channel.Reader.Count + _released.Count;
        }
    }

    /// <inheritdoc/>
    public override bool IsCompleted => _completed;

    /// <inheritdoc/>
    public override bool TryWrite(T item) => Offer(item) is Offered.Kept or Offered.Shed;   // refused: the caller learns it was not kept

    /// <inheritdoc/>
    internal override bool TryTake(T item) => Offer(item) is Offered.Kept or Offered.Shed or Offered.Refused;

    /// <summary>
    /// Kept in memory: <see cref="ZabbixDurableWrite.Kept"/> only for a record the store holds now; one it shed, had no
    /// room for or is closed to is <see cref="ZabbixDurableWrite.NotKept"/>.
    /// </summary>
    /// <remarks>
    /// A record <c>DropWrite</c> turned away is not kept, and not refused for good: this is the write of a receiver that
    /// answers a peer, and a peer that still holds the record (an agent) sends it again, so the mode costs such a peer
    /// nothing; one that doesn't (<c>zabbix_sender</c>) has lost it either way. The durable store answers the same.
    /// </remarks>
    internal override ValueTask<ZabbixDurableWrite> TryWriteDurablyAsync(T item, CancellationToken cancellationToken) => ValueTask.FromResult(Offer(item) switch
    {
        Offered.Kept => ZabbixDurableWrite.Kept,
        Offered.Refused => ZabbixDurableWrite.Refused,
        _ => ZabbixDurableWrite.NotKept,
    });

    private enum Offered
    {
        Kept,
        Shed,
        Refused,
        Full,
        Closed,
    }

    private Offered Offer(T item)
    {
        if (_completed) return Offered.Closed;                                          // closed: not a drop, a refusal
        if (GetRefusalReason(item) is { } refusal)
        {
            Drop(refusal);
            return Offered.Refused;
        }
        if (!HasRoomForBytes()) return _policy.FullMode == BoundedChannelFullMode.Wait ? Offered.Full : ShedIncoming();
        if (TryAdd(item)) return Offered.Kept;                                            // under DropOldest or DropNewest an older record was shed, counted
        if (_completed) return Offered.Closed;
        return _policy.FullMode != BoundedChannelFullMode.DropWrite ? Offered.Full : ShedIncoming();
    }

    private Offered ShedIncoming()
    {
        Drop(ZabbixStoreDropReason.DropWrite);
        return Offered.Shed;
    }

    // Whether the bytes leave room for a record, however large: the one that reaches the limit is taken, so a record larger
    // than the limit is kept while it's the only one. DropOldest makes the room.
    private bool HasRoomForBytes()
    {
        if (_sizeOf is null || Interlocked.Read(ref _bytes) < _full) return true;
        if (_policy.FullMode != BoundedChannelFullMode.DropOldest) return false;
        lock (_gate)                                                                    // with the consumer, whose peek must meet the entry it then reads
        {
            while (Interlocked.Read(ref _bytes) >= _full && TryRead(out _)) Drop(ZabbixStoreDropReason.DropOldest);
        }
        return true;
    }

    // Counted before it's written: the consumer may read it, and count it out, before this thread goes on.
    private bool TryAdd(T item)
    {
        ZabbixStoreEntry<T> entry = Entry(item);
        if (_sizeOf is null) return _channel.Writer.TryWrite(entry);
        long size = _sizeOf(item);
        Interlocked.Add(ref _bytes, size);
        if (_channel.Writer.TryWrite(entry)) return true;
        Interlocked.Add(ref _bytes, -size);
        return false;
    }

    private bool TryRead(out ZabbixStoreEntry<T> entry)
    {
        if (!_channel.Reader.TryRead(out entry)) return false;
        Left(entry);
        return true;
    }

    private void Left(in ZabbixStoreEntry<T> entry)
    {
        if (_sizeOf is null) return;
        Interlocked.Add(ref _bytes, -_sizeOf(entry.Record));
        _ = _room.Writer.TryWrite(true);                                               // full: already signalled
    }

    /// <inheritdoc/>
    public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default)
        => _policy.FullMode == BoundedChannelFullMode.DropWrite && !_completed ? ValueTask.FromResult(true)
            : _sizeOf is not null && _policy.FullMode == BoundedChannelFullMode.Wait ? WaitForRoomAsync(cancellationToken)
            : _channel.Writer.WaitToWriteAsync(cancellationToken);

    // Room for bytes, then for a record. A writer that finds room passes the signal on, so records that left at once resume
    // every writer there is room for.
    private async ValueTask<bool> WaitForRoomAsync(CancellationToken cancellationToken)
    {
        while (!_completed && Interlocked.Read(ref _bytes) >= _full)
        {
            if (!await _room.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return false;
            _room.Reader.TryRead(out _);
        }
        _ = _room.Writer.TryWrite(true);
        return await _channel.Writer.WaitToWriteAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteMeasuredAsync(T item, CancellationToken cancellationToken)
    {
        while (true)
        {
            Offered offered = Offer(item);
            if (offered == Offered.Closed || (offered == Offered.Full && !await WaitForRoomAsync(cancellationToken).ConfigureAwait(false))) throw new ChannelClosedException();
            if (offered != Offered.Full) return;
        }
    }

    /// <inheritdoc/>
    public override ValueTask WriteAsync(T item, CancellationToken cancellationToken = default)
    {
        if (_sizeOf is not null) return WriteMeasuredAsync(item, cancellationToken);
        if (!_completed && GetRefusalReason(item) is { } refusal)                              // closed first: the channel's own ChannelClosedException
        {
            Drop(refusal);
            return ValueTask.CompletedTask;
        }
        if (_policy.FullMode == BoundedChannelFullMode.DropWrite && !_completed)
        {
            ZabbixStoreEntry<T> entry = Entry(item);
            if (_channel.Writer.TryWrite(entry)) return ValueTask.CompletedTask;
            if (!_completed)
            {
                Drop(ZabbixStoreDropReason.DropWrite);                                  // full: the incoming record is shed, as the channel's DropWrite would
                return ValueTask.CompletedTask;
            }
        }
        return _channel.Writer.WriteAsync(Entry(item), cancellationToken);                // the channel's own pooled wait, no layer over it
    }

    // Not yet numbered: TryLease gives the sequence as it takes the entry out of the channel, in the channel's order.
    private ZabbixStoreEntry<T> Entry(T item) => new(0, Time.GetUtcNow(), item);

    /// <inheritdoc/>
    public override bool TryComplete(Exception? error = null)
    {
        _completed = true;
        _ = _room.Writer.TryComplete();                                                // false: completed before
        return _channel.Writer.TryComplete(error);
    }

    /// <inheritdoc/>
    public override ValueTask<bool> WaitToLeaseAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return ValueTask.FromResult(false);                              // disposed: what it held is gone
        lock (_gate) if (_released.Count > 0) return ValueTask.FromResult(true);
        return _channel.Reader.WaitToReadAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override bool TryLease(out ZabbixStoreEntry<T> entry)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                entry = default;
                return false;
            }
            while (_released.TryDequeue(out entry))
            {
                if (Expired(entry)) continue;
                _leased.Add(entry);
                return true;
            }
            // Read, number and hold as one step, so _leased stays ascending and a Release or Acknowledge never sees an
            // entry out of the channel without its sequence. The lease is the channel's one reader (SingleReader); an
            // overflow sheds inside the channel before an entry is numbered, so a drop never leaves a gap in the sequence.
            while (TryRead(out entry))
            {
                if (Expired(entry)) continue;
                entry = entry with { Sequence = ++_sequence };
                _leased.Add(entry);
                return true;
            }
        }
        entry = default;
        return false;
    }

    /// <inheritdoc/>
    public override bool TryPeek(out ZabbixStoreEntry<T> entry)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                entry = default;
                return false;
            }
            if (_released.TryPeek(out entry)) return true;
            while (_channel.Reader.TryPeek(out entry))
            {
                if (!Expired(entry))
                {
                    entry = entry with { Sequence = _sequence + 1 };                     // the sequence TryLease will give it
                    return true;
                }
                TryRead(out _);                                                         // the one reader: it is the one peeked
            }
        }
        return false;
    }

    /// <inheritdoc/>
    public override void Acknowledge(long sequence)
    {
        int count = 0;
        lock (_gate)
        {
            while (count < _leased.Count && _leased[count].Sequence <= sequence) count++;
            if (count > 0) _leased.RemoveRange(0, count);
        }
        OnAcknowledged(count);
    }

    /// <inheritdoc/>
    public override void Release(long sequence)
    {
        lock (_gate)
        {
            // _leased is ascending by sequence, so what is leased above the cursor is its tail. It goes back merged with
            // what an earlier release still holds, by sequence: records handed out again from an earlier release are in
            // the tail, and the rest of that release may be younger or older than they are (released to 2, one leased
            // again, then released to 0), so appending would hand them out, and hold them in _leased, out of order.
            int cut = _leased.Count;
            while (cut > 0 && _leased[cut - 1].Sequence > sequence) cut--;
            if (cut == _leased.Count) return;
            if (_released.Count == 0)
            {
                for (int i = cut; i < _leased.Count; i++) _released.Enqueue(_leased[i]);
            }
            else
            {
                ZabbixStoreEntry<T>[] earlier = _released.ToArray();
                _released.Clear();
                int a = 0, b = cut;
                while (a < earlier.Length || b < _leased.Count)
                    _released.Enqueue(b == _leased.Count || (a < earlier.Length && earlier[a].Sequence < _leased[b].Sequence) ? earlier[a++] : _leased[b++]);
            }
            _leased.RemoveRange(cut, _leased.Count - cut);
        }
    }

    /// <summary>Completes the writer face: a pending lease wait or stream read ends, and what the store held is gone with it.</summary>
    /// <returns>When done.</returns>
    protected override ValueTask DisposeAsyncCore()
    {
        _completed = true;
        lock (_gate) _disposed = true;                                                  // after this no lease or peek hands anything out
        _ = _room.Writer.TryComplete();
        _ = _channel.Writer.TryComplete();                                                 // false: completed before disposal
        return base.DisposeAsyncCore();
    }

    private bool Expired(in ZabbixStoreEntry<T> entry)
    {
        if (GetExpiryReason(entry) is not { } reason) return false;
        Drop(reason);
        return true;
    }

    /// <summary>The records, in arrival order, as they arrive; ends when the store is complete and empty.</summary>
    /// <param name="cancellationToken">Stops the stream.</param>
    /// <returns>The records.</returns>
    public override IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => ReadAsync(cancellationToken);

    // What a lease reader released comes first: it is older than anything still in the channel.
    private async IAsyncEnumerator<T> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            while (TryTakeReleased(out T? released)) yield return released;
            if (!await _channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) break;
            while (!_disposed && TryRead(out ZabbixStoreEntry<T> entry))
            {
                if (Expired(entry)) continue;
                yield return entry.Record;
            }
        }
        while (TryTakeReleased(out T? released)) yield return released;
    }

    private bool TryTakeReleased([MaybeNullWhen(false)] out T record)
    {
        lock (_gate)
        {
            while (!_disposed && _released.TryDequeue(out ZabbixStoreEntry<T> entry))
            {
                if (Expired(entry)) continue;
                record = entry.Record;
                return true;
            }
        }
        record = default;
        return false;
    }
}
