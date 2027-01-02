// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Represents a store that keeps records in memory while they are sent as fast as they come, and moves them to a durable
/// store when they aren't: Zabbix proxy's <c>ProxyBufferMode=hybrid</c>. A push agent's or a proxy's builder uses one with
/// <c>UseHybridStore</c>.
/// </summary>
/// <remarks>
/// <para>In memory, a write touches no disk. The store spills when its memory is three quarters full
/// (<see cref="ZabbixStorePolicy{T}.MemoryBufferSize"/>), when the oldest record waiting in it is older than
/// <see cref="ZabbixStorePolicy{T}.MemoryBufferAge"/>, and when it's disposed. Once it has spilled, every record goes through
/// the durable store, so the order holds, until the consumer has caught up with it; then the store is back in memory
/// (<see cref="IsSpilled"/>). It starts spilled when an earlier process left records behind, and those go first.</para>
/// <para>A record waits in memory until the durable store has committed it. While the durable store fails, records stay in
/// memory and the move is tried again; only a memory that is full by then sheds, as <c>FullMode</c> says.</para>
/// <para>A process that is killed loses what only memory held: everything while the store is in memory, and once it has
/// spilled the records not yet committed. A disposed store loses nothing:
/// it commits what is left, the leased records that were not acknowledged included.</para>
/// <para><see cref="ZabbixStorePolicy{T}.MaxItems"/> caps the two together. Sequences are the store's own, from 1 in each
/// process, whatever the durable store numbers its records.</para>
/// <para>
/// Any number of threads may write to the store at once; one consumer reads it.
/// </para>
/// </remarks>
/// <typeparam name="T">The record.</typeparam>
public sealed class ZabbixHybridStore<T> : ZabbixStore<T>
{
    // The most records one move commits.
    private const int MaxBatch = 1024;

    private static readonly TimeSpan s_firstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_longestRetry = TimeSpan.FromSeconds(30);

    // How often a spilled store lets go of records past MaxAge that nobody asks for, as Zabbix's housekeeper does.
    private static readonly TimeSpan s_trimInterval = TimeSpan.FromMinutes(1);

    private readonly ZabbixPersistentStore<T> _durable;
    private readonly ZabbixStorePolicy<T> _policy;
    private readonly Func<T, long> _sizeOf;
    private readonly long _full;                                                        // the memory's limit, in bytes
    private readonly long _spillAt;
    private readonly Lock _gate = new();
    // One slot each, extra signals dropped: there is something to move, something to lease, room for a waiting writer.
    private readonly Channel<bool> _work = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Channel<bool> _room = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _stop = new();
    private Task? _mover;                                                               // started at the first use
    private ITimer? _trimmer;

    // ----- under _gate ----------------------------------------------------------------------------------------------
    private Queue<Waiting> _memory = new();                                             // waiting in memory, oldest first: newer than all the durable store holds
    private readonly List<Leased> _out = [];                                            // handed out, not acknowledged, by sequence; those from _cursor on were released
    private int _cursor;
    private int _outOfMemory;                                                           // of _out, those only memory holds
    private int _outOfDurable;                                                          // of _out, those the durable store holds
    private long _bytes;                                                                // what _memory takes
    private long _sequence;
    private long _movingBytes;                                                          // what those take, which counts against the limit once a move has failed
    private int _moving;                                                                // in the durable store's hands, not committed yet
    private int _handing;                                                               // of _outOfMemory, those on their way into the durable store, which counts them too
    private bool _spilled = true;                                                       // until the durable store is known to hold nothing
    private bool _caughtUp = true;                                                      // spilled, and the consumer has all but the move under way
    private bool _failing;                                                              // the last move, or the open, failed
    private bool _trim;
    private bool _announced;                                                            // event 2002 was logged, and 2003 not yet
    private Exception? _error;
    private volatile bool _completed;
    private volatile bool _disposed;

    /// <summary>Puts memory in front of <paramref name="durable"/>, with its policy and clock; silent, counting on a meter of its own.</summary>
    /// <param name="durable">The store to spill to. This store owns it from here on, and disposes it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="durable"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The record isn't a <see cref="ZabbixValue"/> and the policy has no <c>SizeOf</c>.</exception>
    public ZabbixHybridStore(ZabbixPersistentStore<T> durable)
        : this(durable, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>Puts memory in front of <paramref name="durable"/>, with its policy, and the application's logging, clock and meters.</summary>
    /// <param name="durable">The store to spill to. This store owns it from here on, and disposes it.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock a record is stamped with; the durable store's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with, for both stores; this one owns its meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="durable"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The record isn't a <see cref="ZabbixValue"/> and the policy has no <c>SizeOf</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The policy's <c>MemoryBufferSize</c> is below 1, or its <c>MemoryBufferAge</c> isn't more than zero.</exception>
    public ZabbixHybridStore(ZabbixPersistentStore<T> durable, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : base((durable ?? throw new ArgumentNullException(nameof(durable))).Policy, loggers, time ?? durable.Clock, meters)
    {
        _policy = Policy;
        _durable = durable;
        _full = _policy.MemoryBufferSize ?? ZabbixStorePolicy<T>.DefaultMemoryBufferSize;
        if (_full < 1) throw new ArgumentOutOfRangeException(nameof(durable), _full, "MemoryBufferSize must be at least 1 when set.");
        if (_policy.MemoryBufferAge is { } age && age <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(durable), age, "MemoryBufferAge must be more than zero when set.");
        _spillAt = Math.Max(1, _full - (_full / 4));
        _sizeOf = _policy.GetSizeEstimate();
        durable.CountOn(this);
        durable.Waking = () => Signal(_wake);
    }

    /// <summary>
    /// Gets whether records go through the durable store: <see langword="false"/> while the store runs in memory. It's
    /// <see langword="true"/> at first, until the durable store has been opened and found empty.
    /// </summary>
    public bool IsSpilled
    {
        get
        {
            lock (_gate) return _spilled;
        }
    }

    /// <summary>Records held, in memory and in the durable store, leased or not. Until the durable store has been opened, what an earlier process left isn't counted.</summary>
    public override int Count
    {
        get
        {
            lock (_gate) return CountLocked();
        }
    }

    /// <inheritdoc/>
    public override bool IsCompleted => _completed;

    /// <inheritdoc/>
    internal override bool IsDurable => true;

    private int CountLocked() => _memory.Count + _outOfMemory + _durable.Count - _handing;

    // ----- the writer face ---------------------------------------------------------------------------------------

    /// <summary>
    /// Keeps <paramref name="item"/> in memory under the policy. A record the store has no room for is shed or refused as
    /// <c>FullMode</c> says, even while a move that will make room is under way: <see cref="WriteAsync"/> waits for it.
    /// </summary>
    /// <param name="item">The record.</param>
    /// <returns>Whether it was taken (or taken and dropped by the overflow policy, as a bounded channel's drop modes are).</returns>
    public override bool TryWrite(T item)
    {
        if (_completed) return false;
        if (GetRefusalReason(item) is { } refusal)
        {
            Drop(refusal);
            return false;
        }
        return Accept(item) is Accepted.Kept or Accepted.Shed;
    }

    /// <inheritdoc/>
    internal override bool TryTake(T item)
    {
        if (_completed) return false;
        if (GetRefusalReason(item) is { } refusal)
        {
            Drop(refusal);
            return true;                                                                // taken and dropped: not offered again
        }
        return Accept(item) is Accepted.Kept or Accepted.Shed;
    }

    /// <summary>
    /// Writes <paramref name="item"/>: when this completes, the record is in memory or was dropped by the policy (counted). It
    /// waits while a full memory is being moved to the durable store, and under <see cref="BoundedChannelFullMode.Wait"/> for
    /// as long as there is no room.
    /// </summary>
    /// <param name="item">The record.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>When the record is kept or dropped.</returns>
    /// <exception cref="ChannelClosedException">The writer face was completed.</exception>
    public override async ValueTask WriteAsync(T item, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (_completed) throw new ChannelClosedException();
            if (GetRefusalReason(item) is { } refusal)
            {
                Drop(refusal);
                return;
            }
            switch (Accept(item, waits: true))
            {
                case Accepted.Closed:
                    throw new ChannelClosedException();
                case Accepted.Full:
                    await WaitWhileAsync(IsBlockedLocked, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    return;
            }
        }
    }

    /// <inheritdoc/>
    public override async ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default)
    {
        if (_policy.FullMode == BoundedChannelFullMode.Wait) await WaitWhileAsync(IsFullLocked, cancellationToken).ConfigureAwait(false);
        return !_completed;
    }

    /// <summary>
    /// Kept in memory, as a memory store keeps it: a clean stop saves it and a killed process doesn't. It waits while a full
    /// memory is being moved, so a trapper's peers are slowed rather than their values shed.
    /// </summary>
    internal override async ValueTask<ZabbixDurableWrite> TryWriteDurablyAsync(T item, CancellationToken cancellationToken)
    {
        if (_completed) return ZabbixDurableWrite.NotKept;
        if (GetRefusalReason(item) is { } refusal)
        {
            Drop(refusal);
            return ZabbixDurableWrite.Refused;
        }
        while (true)
        {
            await WaitWhileAsync(IsMakingRoomLocked, cancellationToken).ConfigureAwait(false);
            Accepted accepted = Accept(item, waits: true);
            if (accepted == Accepted.Kept) return ZabbixDurableWrite.Kept;
            if (accepted != Accepted.Full || !IsMakingRoom()) return ZabbixDurableWrite.NotKept;
        }
    }

    private enum Accepted
    {
        Kept,
        Shed,
        Full,
        Closed,
    }

    // What a writer that can wait is told while room is being made is Full, never a drop.
    private Accepted Accept(T item, bool waits = false)
    {
        long size = _sizeOf(item);
        bool spilled = false, move;
        ZabbixStoreDropReason? shed = null;
        Accepted accepted = Accepted.Kept;
        int count;
        lock (_gate)
        {
            if (_completed) return Accepted.Closed;
            DateTimeOffset now = Time.GetUtcNow();
            if (waits && IsMakingRoomLocked()) return Accepted.Full;
            if (IsFullLocked())
            {
                switch (_policy.FullMode)
                {
                    case BoundedChannelFullMode.Wait:
                        return Accepted.Full;
                    case BoundedChannelFullMode.DropWrite:
                        shed = ZabbixStoreDropReason.DropWrite;
                        accepted = Accepted.Shed;
                        break;
                    default:
                        // The oldest goes. Over MaxItems once spilled, that's one of the durable store's, which sheds it as it
                        // takes the next; and with every record held in flight, the incoming one goes.
                        if (_spilled && !IsMemoryFullLocked()) break;
                        shed = ZabbixStoreDropReason.DropOldest;
                        if (_memory.TryDequeue(out Waiting oldest)) _bytes -= oldest.Size;
                        else accepted = Accepted.Shed;
                        break;
                }
            }
            if (accepted == Accepted.Kept)
            {
                _memory.Enqueue(new Waiting(new ZabbixStoreEntry<T>(0, now, item), size));
                _bytes += size;
                if ((!_spilled || _caughtUp) && IsSpillDueLocked(now))
                {
                    spilled = !_announced;
                    _announced = true;
                    _spilled = true;
                    _caughtUp = false;
                }
            }
            move = _spilled;
            count = _memory.Count;
        }
        if (shed is { } reason) Drop(reason);
        if (spilled) StoreLog.StorageSpilled(Logger, Name, count);
        if (move) Kick();
        Signal(_wake);
        return accepted;
    }

    private bool IsSpillDueLocked(DateTimeOffset now)
        => _bytes >= _spillAt || (_policy.MemoryBufferAge is { } age && _memory.TryPeek(out Waiting oldest) && now - oldest.Entry.Timestamp > age);

    private bool IsMemoryFullLocked() => _bytes + (_failing ? _movingBytes : 0) >= _full;

    private bool IsFullLocked() => IsMemoryFullLocked() || (_policy.MaxItems is int max && CountLocked() >= max);

    // A full memory that is being moved: room comes without shedding, unless the durable store fails.
    private bool IsMakingRoomLocked() => _spilled && !_failing && _bytes >= _full;

    private bool IsMakingRoom()
    {
        lock (_gate) return IsMakingRoomLocked();
    }

    // What keeps WriteAsync waiting: room on its way, or under Wait none at all.
    private bool IsBlockedLocked() => IsMakingRoomLocked() || (_policy.FullMode == BoundedChannelFullMode.Wait && IsFullLocked());

    // One signal wakes one waiting writer, and a writer that finds room passes it on, as in ZabbixPersistentStore<T>.
    private async ValueTask WaitWhileAsync(Func<bool> blockedLocked, CancellationToken cancellationToken)
    {
        bool waited = false;
        while (true)
        {
            bool blocked;
            lock (_gate) blocked = !_completed && blockedLocked();
            if (!blocked) break;
            waited = true;
            Kick();
            if (!await _room.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) return;
            _room.Reader.TryRead(out _);
        }
        if (waited) Signal(_room);
    }

    /// <inheritdoc/>
    public override bool TryComplete(Exception? error = null)
    {
        lock (_gate)
        {
            if (_completed) return false;
            _error = error;
            _completed = true;
        }
        Signal(_wake);
        Signal(_room);
        return true;
    }

    // ----- the acknowledged face ---------------------------------------------------------------------------------

    /// <inheritdoc/>
    public override bool TryLease(out ZabbixStoreEntry<T> entry) => TryNext(lease: true, out entry);

    /// <inheritdoc/>
    public override bool TryPeek(out ZabbixStoreEntry<T> entry) => TryNext(lease: false, out entry);

    private bool TryNext(bool lease, out ZabbixStoreEntry<T> entry)
    {
        bool found, returned;
        lock (_gate) found = TryNextLocked(lease, out entry, out returned);
        if (returned) Returned();
        if (found && lease) Signal(_room);
        else if (!found && IsSpilled) Kick();
        return found;
    }

    // Released records first, then the durable store's, then memory's: oldest first, whatever holds them.
    private bool TryNextLocked(bool lease, out ZabbixStoreEntry<T> entry, out bool returned)
    {
        returned = false;
        entry = default;
        if (_disposed) return false;
        while (_cursor < _out.Count)
        {
            Leased released = _out[_cursor];
            if (released.Dropped)
            {
                _cursor++;
                continue;
            }
            if (GetExpiryReason(released.Entry) is { } reason)
            {
                DropReleasedLocked(released);
                Drop(reason);
                continue;
            }
            entry = released.Entry;
            if (lease) _cursor++;
            return true;
        }
        if (_spilled)
        {
            if (lease ? _durable.TryLease(out ZabbixStoreEntry<T> stored) : _durable.TryPeek(out stored))
            {
                entry = stored with { Sequence = _sequence + 1 };
                if (lease) HandOutLocked(entry, stored.Sequence);
                return true;
            }
            if (!TryReturnLocked()) return false;
            returned = true;
        }
        while (_memory.TryPeek(out Waiting next))
        {
            ZabbixStoreDropReason? expired = GetExpiryReason(next.Entry);
            if (lease || expired is not null)
            {
                _memory.Dequeue();
                _bytes -= next.Size;
            }
            if (expired is { } reason)
            {
                Drop(reason);
                continue;
            }
            entry = next.Entry with { Sequence = _sequence + 1 };
            if (lease) HandOutLocked(entry, stored: null);
            return true;
        }
        return false;
    }

    // The durable store removes only what is acknowledged with everything before it, so a record of its own that is behind
    // one still leased keeps its place until that one is acknowledged.
    private void DropReleasedLocked(in Leased released)
    {
        if (released.Stored is { } stored)
        {
            if (_cursor > 0)
            {
                _out[_cursor++] = released with { Dropped = true };
                return;
            }
            _durable.Acknowledge(stored);
            _outOfDurable--;
        }
        else
        {
            _outOfMemory--;
        }
        _out.RemoveAt(_cursor);
    }

    private void HandOutLocked(in ZabbixStoreEntry<T> entry, long? stored)
    {
        _sequence = entry.Sequence;
        _out.Add(new Leased(entry, stored));
        _cursor = _out.Count;
        if (stored is null) _outOfMemory++;
        else _outOfDurable++;
    }

    // The durable store had nothing more to hand out: back to memory, once nothing is on its way into it either. While
    // much still waits in memory the move goes on, so a store at its limit doesn't change over with every page.
    private bool TryReturnLocked()
    {
        if (!_durable.IsOpen || _durable.Count - _outOfDurable > _moving) return false;
        if (!_caughtUp && _bytes >= _spillAt / 2) return false;
        _caughtUp = true;                                                               // no further move starts
        if (_moving > 0) return false;
        _spilled = false;
        return true;
    }

    /// <inheritdoc/>
    public override async ValueTask<bool> WaitToLeaseAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (TryPeek(out _)) return true;
            Exception? fault;
            lock (_gate)
            {
                if (_disposed) return false;
                fault = _spilled ? _durable.TakeFault() : null;
                if (fault is null && _completed && !_spilled && _memory.Count == 0)
                {
                    if (_error is null) return false;
                    fault = _error;
                }
            }
            if (fault is not null) ExceptionDispatchInfo.Throw(fault);
            if (await _wake.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) _wake.Reader.TryRead(out _);
        }
    }

    /// <inheritdoc/>
    internal override ValueTask OpenAtStartAsync(CancellationToken cancellationToken) => _durable.OpenAtStartAsync(cancellationToken);

    /// <inheritdoc/>
    internal override async ValueTask<bool> TryLoadAsync(CancellationToken cancellationToken)
    {
        if (TryPeek(out _)) return true;
        if (!IsSpilled) return false;
        await _durable.TryLoadAsync(cancellationToken).ConfigureAwait(false);
        return TryPeek(out _);
    }

    /// <inheritdoc/>
    public override void Acknowledge(long sequence)
    {
        int count = 0, memory = 0;
        lock (_gate)
        {
            if (_disposed) return;                                                      // kept: the next process leases it again
            long? stored = null;
            for (; count < _cursor && _out[count].Entry.Sequence <= sequence; count++)
            {
                if (_out[count].Stored is { } durable)
                {
                    stored = durable;
                    _outOfDurable--;
                }
                else
                {
                    memory++;
                    _outOfMemory--;
                }
            }
            if (count == 0) return;
            _out.RemoveRange(0, count);
            _cursor -= count;
            if (stored is { } through) _durable.Acknowledge(through);
        }
        OnAcknowledged(memory);
        Signal(_room);
        Signal(_wake);
    }

    /// <inheritdoc/>
    public override void Release(long sequence)
    {
        lock (_gate)
        {
            while (_cursor > 0 && _out[_cursor - 1].Entry.Sequence > sequence) _cursor--;
        }
        Signal(_wake);
    }

    /// <summary>
    /// Leases and at once acknowledges records, oldest first, for the one consumer. Waits for more while the writer face is
    /// open, and ends when it is complete and drained, throwing the completion error then, if the writer completed with one.
    /// </summary>
    /// <param name="cancellationToken">Stops the stream.</param>
    /// <returns>The records.</returns>
    public override IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => ReadAsync(cancellationToken);

    private async IAsyncEnumerator<T> ReadAsync(CancellationToken cancellationToken)
    {
        while (await WaitToLeaseAsync(cancellationToken).ConfigureAwait(false))
        {
            while (TryLease(out ZabbixStoreEntry<T> entry))
            {
                Acknowledge(entry.Sequence);
                yield return entry.Record;
            }
        }
    }

    // ----- the move from memory to the durable store ----------------------------------------------------------------

    private void Kick()
    {
        if (Volatile.Read(ref _mover) is null)
        {
            lock (_gate)
            {
                if (_disposed) return;
                if (_policy.MaxAge is not null) _trimmer ??= Time.CreateTimer(static store => (store as ZabbixHybridStore<T>)?.Trim(), this, s_trimInterval, s_trimInterval);
                _mover ??= MoveAsync();                                                 // returns at its first yield: cheap under the gate
            }
        }
        Signal(_work);
    }

    private void Trim()
    {
        lock (_gate)
        {
            if (!_spilled || _disposed) return;
            _trim = true;
        }
        Signal(_work);
    }

    // A signal that is already there says it: false means the store is disposed, when there is nobody left to wake.
    private static void Signal(Channel<bool> channel) => _ = channel.Writer.TryWrite(true);

    private async Task MoveAsync()
    {
        await Task.Yield();
        TimeSpan retry = s_firstRetry;
        try
        {
            while (await _work.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                _work.Reader.TryRead(out _);
                while (!_disposed)
                {
                    bool? moved = await MoveOnceAsync().ConfigureAwait(false);
                    if (moved is null) break;
                    if (moved is true)
                    {
                        retry = s_firstRetry;
                        continue;
                    }
                    await Task.Delay(retry, Time, _stop.Token).ConfigureAwait(false);
                    retry = retry * 2 > s_longestRetry ? s_longestRetry : retry * 2;
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // disposed: DisposeAsyncCore saves the rest
        }
    }

    // One batch, oldest first. Null when there is nothing to move, false when the durable store failed, which it has logged.
    private async ValueTask<bool?> MoveOnceAsync()
    {
        Task opening = _durable.OpenedAsync(_stop.Token).AsTask();
        await opening.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Token.ThrowIfCancellationRequested();
        if (!opening.IsCompletedSuccessfully)
        {
            Settle(failing: true);
            return false;
        }

        if (await HandOverAsync().ConfigureAwait(false) is false) return false;

        bool trim, returned = false, again = false;
        List<Waiting> batch = [];
        Task<bool>[] commits = [];
        lock (_gate)
        {
            trim = _trim;
            _trim = false;
            // Caught up is also how a store starts: with nothing left behind by an earlier process, it goes straight to memory.
            if (_spilled && _caughtUp) returned = TryReturnLocked();
            // Since the hand-over above, the consumer may have taken the store back to memory and leased from it, and a write
            // spilled it again: what it leased goes first, or the next process finds the batch in front of it.
            if (NeedsHandOverLocked())
            {
                again = true;
            }
            else if (_spilled && !_caughtUp)
            {
                while (batch.Count < MaxBatch && _memory.TryDequeue(out Waiting next))
                {
                    _bytes -= next.Size;
                    _movingBytes += next.Size;
                    batch.Add(next);
                }
                _moving = batch.Count;
                if (batch.Count > 0) commits = _durable.Adopt(batch.ConvertAll(static waiting => waiting.Entry));
            }
        }
        if (returned) Returned();
        if (batch.Count > 0) Signal(_room);                                             // its place in memory is free before it is committed
        if (trim) await _durable.TryLoadAsync(_stop.Token).ConfigureAwait(false);       // which drops the expired it finds first
        if (batch.Count == 0)
        {
            // Told only of a change: a consumer that finds nothing asks for a turn of this loop, and must not wake itself.
            if (returned || IsFailing) Settle(failing: false);
            return again ? true : null;
        }

        await Task.WhenAll((IEnumerable<Task>)commits).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        int faulted = commits.Count(static commit => !commit.IsCompletedSuccessfully);
        // None was taken: the durable store is down, or full. Some were, and a disk that failed or filled up under the rest:
        // those go back too. What fails for another reason, while the store takes others, it can't hold.
        List<Waiting> back = faulted == batch.Count ? batch : [.. batch.Where((_, i) => commits[i].Exception?.InnerException is IOException)];
        for (int i = back.Count; i < faulted; i++) Drop(ZabbixStoreDropReason.Faulted);
        lock (_gate)
        {
            if (back.Count > 0)
            {
                // In front of what came since.
                _bytes += back.Sum(static waiting => waiting.Size);
                _memory = new Queue<Waiting>([.. back, .. _memory]);
            }
            _moving = 0;
            _movingBytes = 0;
        }
        Settle(failing: back.Count > 0);
        return back.Count == 0;
    }

    // What the consumer had leased from memory when the store spilled is older than all that is about to be moved, so it goes
    // into the durable store first: the next process, if this one ends before it is acknowledged, finds the records in order.
    // It stays leased, here and there. False when the durable store failed.
    private async ValueTask<bool> HandOverAsync()
    {
        List<ZabbixStoreEntry<T>> handed;
        Task<long>[] commits;
        lock (_gate)
        {
            if (!NeedsHandOverLocked()) return true;
            handed = [.. _out.Where(static leased => leased.IsToHandOver).Select(static leased => leased.Entry)];
            commits = _durable.AdoptLeased(handed);
            _moving = _handing = handed.Count;
        }
        await Task.WhenAll((IEnumerable<Task>)commits).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        bool down = commits.All(static commit => !commit.IsCompletedSuccessfully) || commits.Any(static commit => commit.Exception?.InnerException is IOException);
        var sequences = new long[commits.Length];                                       // 0 for one that failed
        for (int i = 0; i < commits.Length; i++) sequences[i] = commits[i].IsCompletedSuccessfully ? await commits[i].ConfigureAwait(false) : 0;
        long settled = 0;
        lock (_gate)
        {
            _moving = _handing = 0;
            for (int i = 0; i < sequences.Length; i++)
            {
                int at = _out.FindIndex(leased => leased.Entry.Sequence >= handed[i].Sequence);
                if (at < 0) at = _out.Count;
                bool held = at < _out.Count && _out[at].Entry.Sequence == handed[i].Sequence;
                long stored = sequences[i];
                if (stored == 0)
                {
                    if (held && !down) _out[at] = _out[at] with { Unholdable = true };  // memory alone keeps it: not tried again
                    continue;
                }
                if (held)
                {
                    _out[at] = _out[at] with { Stored = stored };
                    _outOfMemory--;
                    _outOfDurable++;
                }
                else if (at == 0)
                {
                    settled = stored;                                                   // acknowledged, or dropped, while it was committed
                }
                else
                {
                    // Dropped behind one still leased: it keeps its place until that one is acknowledged (DropReleasedLocked).
                    _out.Insert(at, new Leased(handed[i], stored, Dropped: true));
                    _outOfDurable++;
                    if (at < _cursor) _cursor++;
                }
            }
            if (settled > 0) _durable.Remove(settled, counted: false);
        }
        if (down) Settle(failing: true);
        return !down;
    }

    private bool NeedsHandOverLocked() => _spilled && !_caughtUp && _outOfMemory > 0 && _out.Exists(static leased => leased.IsToHandOver);

    /// <summary>Whether the last move, or the durable store's open, failed.</summary>
    internal bool IsFailing
    {
        get
        {
            lock (_gate) return _failing;
        }
    }

    // Back in memory: worth a line only when the store had said it left.
    private void Returned()
    {
        if (Interlocked.Exchange(ref _announced, false)) StoreLog.StorageReturned(Logger, Name);
    }

    private void Settle(bool failing)
    {
        lock (_gate) _failing = failing;
        Signal(_room);
        Signal(_wake);
    }

    /// <summary>
    /// Completes the writer face, commits what only memory held to the durable store, the leased records that were not
    /// acknowledged included, and disposes the durable store. What can't be committed is counted <c>faulted</c> and logged.
    /// </summary>
    /// <returns>When the durable store is released.</returns>
    protected override async ValueTask DisposeAsyncCore()
    {
        Task? mover;
        lock (_gate)
        {
            if (_disposed) return;
            _completed = true;
            _disposed = true;
            mover = _mover;
        }
        _ = _wake.Writer.TryComplete();
        _ = _room.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_trimmer is { } trimmer) await trimmer.DisposeAsync().ConfigureAwait(false);
        if (mover is not null) await mover.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await SaveAsync().ConfigureAwait(false);
        await _durable.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    private async ValueTask SaveAsync()
    {
        List<ZabbixStoreEntry<T>> left;
        lock (_gate)
        {
            left = [.. _out.Where(static leased => leased.Stored is null && !leased.Dropped).Select(static leased => leased.Entry), .. _memory.Select(static waiting => waiting.Entry)];
            _out.Clear();
            _cursor = _outOfMemory = _outOfDurable = 0;
            _memory.Clear();
            _bytes = 0;
        }
        int lost = 0;
        foreach (ZabbixStoreEntry<T>[] batch in left.Chunk(MaxBatch))
        {
            if (lost > 0)
            {
                lost += batch.Length;                                                   // it failed once: a stop doesn't wait for each
                continue;
            }
            Task<bool>[] commits = _durable.Adopt(batch);
            await Task.WhenAll((IEnumerable<Task>)commits).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            int faulted = commits.Count(static commit => !commit.IsCompletedSuccessfully);
            if (faulted == batch.Length) lost = faulted;
            else for (int i = 0; i < faulted; i++) Drop(ZabbixStoreDropReason.Faulted);
        }
        for (int i = 0; i < lost; i++) Drop(ZabbixStoreDropReason.Faulted);
        if (lost > 0) StoreLog.StorageNotSaved(Logger, Name, lost);
    }

    private readonly record struct Waiting(ZabbixStoreEntry<T> Entry, long Size);

    /// <summary>A record handed out: <c>Stored</c> is its sequence in the durable store, when that holds it; <c>Unholdable</c>, that it refused it.</summary>
    private readonly record struct Leased(ZabbixStoreEntry<T> Entry, long? Stored, bool Dropped = false, bool Unholdable = false)
    {
        /// <summary>Whether memory alone holds it, and the durable store hasn't refused it.</summary>
        public bool IsToHandOver => Stored is null && !Unholdable;
    }
}
