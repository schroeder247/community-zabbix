// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Community.Zabbix;

/// <summary>
/// Represents a durable store in plain files: no database and no other package. It appends each commit to the newest of a
/// few segment files and flushes it to the disk, and deletes a segment once every value in it has been acknowledged. A push
/// agent's or a proxy's builder uses one with <c>UseFileStore(directory)</c>, or behind memory with
/// <c>UseHybridStore(directory)</c>.
/// </summary>
/// <remarks>
/// <para>The files are in <see cref="Location"/>, a directory of the store's own beneath the one it's given, named after the
/// store. It's made at first use, readable by its owner alone where the platform has file modes. One store owns it: a second
/// one, in this process or another, fails its first use with <see cref="IOException"/>.</para>
/// <para>A commit is one checksummed frame, so a crash or a power cut in the middle of one leaves none of it: the next start
/// drops what is incomplete at the end of the newest file, whose writers were never told it was kept. An acknowledgement is
/// written without a flush of its own, so a power cut can undo the last ones: those values are sent again.</para>
/// <para>A sequence is the value's place in the log, counted from 1, and is never reused, even after the store empties.</para>
/// </remarks>
public sealed class ZabbixFileStore : ZabbixPersistentStore<ZabbixValue>
{
    /// <summary>How long a segment file grows before the next commit starts another.</summary>
    internal const long DefaultSegmentSize = 8L * 1024 * 1024;

    // One index entry for so many bytes of a segment: what a load reads through to find its first record.
    private const int IndexInterval = 64 * 1024;
    private const int ReadWindow = 256 * 1024;
    private const string Extension = ".segment";

    // The most a directory's name takes of the store's own.
    private const int MaxFolded = 80;

    private readonly long _segmentSize;

    // Only the store's loop, which runs one backend operation at a time, touches these, and disposal after it has ended.
    private readonly List<Segment> _segments = [];                                      // oldest first; the last takes the commits
    private readonly List<(long First, long Last)> _removed = [];                       // above _removedThrough, ascending, apart
    private readonly ArrayBufferWriter<byte> _frame = new();
    private byte[] _window = [];
    private SafeFileHandle? _lock;
    private long _removedThrough;
    private long _next = 1;
    private bool _torn;                                                                 // a failed commit could not be cut off: the next starts a file

    /// <summary>A store beneath <paramref name="directory"/> with the default policy: named <c>default</c>, 100,000 values, drop oldest.</summary>
    /// <param name="directory">The directory that holds the store's own.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
    public ZabbixFileStore(string directory)
        : this(directory, policy: null, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>A store beneath <paramref name="directory"/> with <paramref name="policy"/>.</summary>
    /// <param name="directory">The directory that holds the store's own.</param>
    /// <param name="policy">The policy, and the store's name; the defaults when <see langword="null"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
    public ZabbixFileStore(string directory, ZabbixStorePolicy<ZabbixValue>? policy)
        : this(directory, policy, loggers: null, time: null, meters: null)
    {
    }

    /// <summary>A store beneath <paramref name="directory"/> with <paramref name="policy"/> and the application's logging, clock and meters.</summary>
    /// <param name="directory">The directory that holds the store's own.</param>
    /// <param name="policy">The policy, and the store's name; the defaults when <see langword="null"/>.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock a value is stamped with; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The meter factory to count with; the store owns its meter when <see langword="null"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
    public ZabbixFileStore(string directory, ZabbixStorePolicy<ZabbixValue>? policy, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(directory, policy, loggers, time, meters, DefaultSegmentSize)
    {
    }

    internal ZabbixFileStore(string directory, ZabbixStorePolicy<ZabbixValue>? policy, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters, long segmentSize)
        : base(policy, loggers, time, meters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _segmentSize = segmentSize;
        Location = Path.Combine(Path.GetFullPath(directory), ZabbixStoreNames.Fold(Name, MaxFolded));
    }

    /// <summary>Gets the directory that holds this store's files.</summary>
    public string Location { get; }

    /// <inheritdoc/>
    /// <exception cref="IOException">Another store uses the directory, or it can't be read or written.</exception>
    /// <exception cref="InvalidDataException">A file in the directory isn't one of this store's, or was written by a later version of it.</exception>
    protected override async ValueTask<int> OpenAsync(CancellationToken cancellationToken)
    {
        Close();                                                                        // an earlier attempt that failed on the way
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Location);
        else Directory.CreateDirectory(Location, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _lock = File.OpenHandle(Path.Combine(Location, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var files = new List<(long First, string Path)>();
        foreach (string path in Directory.EnumerateFiles(Location, "*" + Extension))
        {
            if (!long.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out long first) || first < 1)
                throw new InvalidDataException($"The file {path} is not a segment of this store.");
            files.Add((first, path));
        }
        files.Sort();
        if (files.Count > 0) _removedThrough = files[0].First - 1;
        for (int i = 0; i < files.Count; i++) await OpenSegmentAsync(files[i].First, files[i].Path, newest: i == files.Count - 1, cancellationToken).ConfigureAwait(false);
        if (_segments.Count == 0) await StartSegmentAsync(cancellationToken).ConfigureAwait(false);
        DeleteRemoved();
        return checked((int)(CountIn(_removedThrough + 1, _next - 1) - _removed.Sum(range => CountIn(range.First, range.Last))));
    }

    /// <inheritdoc/>
    protected override async ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<ZabbixValue>> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        _frame.ResetWrittenCount();
        ZabbixSegmentFormat.WriteAppend(_frame, _next, records);
        if (_torn || (_segments[^1].Length > ZabbixSegmentFormat.Signature.Length && _segments[^1].Length + _frame.WrittenCount > _segmentSize))
        {
            await StartSegmentAsync(cancellationToken).ConfigureAwait(false);
            _torn = false;
            DeleteRemoved();
        }
        Segment newest = _segments[^1];
        try
        {
            await RandomAccess.WriteAsync(newest.File, _frame.WrittenMemory, newest.Length, cancellationToken).ConfigureAwait(false);
            RandomAccess.FlushToDisk(newest.File);
        }
        catch
        {
            CutOff(newest, records.Count);
            throw;
        }
        newest.Add(_next, records.Count, newest.Length, _frame.WrittenCount);
        long first = _next;
        _next += records.Count;
        var sequences = new long[records.Count];
        for (int i = 0; i < sequences.Length; i++) sequences[i] = first + i;
        return sequences;
    }

    /// <inheritdoc/>
    protected override async ValueTask<IReadOnlyList<ZabbixStoreEntry<ZabbixValue>>> LoadAfterAsync(long sequence, int count, CancellationToken cancellationToken)
    {
        long after = Math.Max(sequence, _removedThrough);
        var loaded = new List<ZabbixStoreEntry<ZabbixValue>>();
        foreach (Segment segment in _segments)
        {
            if (loaded.Count >= count) break;
            if (segment.Last <= after) continue;
            await foreach ((long _, ReadOnlyMemory<byte> frame) in ReadFramesAsync(segment, segment.OffsetOf(after + 1), cancellationToken).ConfigureAwait(false))
            {
                if (ZabbixSegmentFormat.TryReadRemove(frame.Span, out _, out _)) continue;
                ZabbixSegmentFormat.ReadRecords(frame.Span, candidate => candidate > after && !IsRemoved(candidate), loaded, count);
                if (loaded.Count >= count) break;
            }
        }
        return loaded;
    }

    /// <inheritdoc/>
    protected override async ValueTask<int> RemoveAsync(long first, long last, CancellationToken cancellationToken)
    {
        first = Math.Max(first, _removedThrough + 1);
        last = Math.Min(last, _next - 1);
        if (first > last) return 0;
        // Not flushed: an acknowledgement a power cut undoes is a value sent again, and the next commit's flush covers it.
        // One that fails or that a crash cuts short is written over: the segment's length doesn't count it.
        _frame.ResetWrittenCount();
        ZabbixSegmentFormat.WriteRemove(_frame, first, last);
        Segment newest = _segments[^1];
        await RandomAccess.WriteAsync(newest.File, _frame.WrittenMemory, newest.Length, cancellationToken).ConfigureAwait(false);
        newest.Length += _frame.WrittenCount;
        int removed = checked((int)(CountIn(first, last) - _removed.Sum(range => CountIn(Math.Max(range.First, first), Math.Min(range.Last, last)))));
        MarkRemoved(first, last);
        DeleteRemoved();
        return removed;
    }

    /// <summary>Commits what was written, as every durable store does, and then lets go of the files.</summary>
    /// <returns>When the files are closed.</returns>
    protected override async ValueTask DisposeAsyncCore()
    {
        await base.DisposeAsyncCore().ConfigureAwait(false);
        Close();
    }

    private void Close()
    {
        foreach (Segment segment in _segments) segment.File.Dispose();
        _segments.Clear();
        _removed.Clear();
        _removedThrough = 0;
        _next = 1;
        _torn = false;
        _lock?.Dispose();
        _lock = null;
    }

    // Reads a segment through: what it holds, what it says was removed, and where its last whole frame ends.
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The segment holds the file, and Close disposes every segment.")]
    private async ValueTask OpenSegmentAsync(long first, string path, bool newest, CancellationToken cancellationToken)
    {
        SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous);
        var segment = new Segment(first, path, file) { Length = RandomAccess.GetLength(file) };
        _segments.Add(segment);                                                         // Close disposes it from here on
        int signature = ZabbixSegmentFormat.Signature.Length;
        SkipTo(first);
        if (segment.Length < signature)
        {
            // Made and never written: the process ended between the two.
            await WriteSignatureAsync(segment, cancellationToken).ConfigureAwait(false);
            return;
        }
        byte[] start = new byte[signature];
        await RandomAccess.ReadAsync(file, start, 0, cancellationToken).ConfigureAwait(false);
        if (!start.AsSpan().SequenceEqual(ZabbixSegmentFormat.Signature)) throw new InvalidDataException($"The file {path} is not a segment this version of the store reads.");

        long whole = signature;
        segment.Damaged = true;                                                         // until it has been read through: a bad frame is passed over
        await foreach ((long offset, ReadOnlyMemory<byte> frame) in ReadFramesAsync(segment, signature, cancellationToken).ConfigureAwait(false))
        {
            if (offset != whole) StoreLog.SegmentDamaged(Logger, Name, path, offset - whole);
            whole = offset + frame.Length;
            if (ZabbixSegmentFormat.TryReadRemove(frame.Span, out long from, out long through))
            {
                MarkRemoved(from, through);
                continue;
            }
            (long sequence, int count) = ZabbixSegmentFormat.ReadAppend(frame.Span);
            SkipTo(sequence);
            segment.Index(sequence, count, offset);
            _next = Math.Max(_next, sequence + count);
        }
        if (whole == segment.Length)
        {
            segment.Damaged = segment.Skipped;
            return;
        }
        // What follows the last whole frame: a commit the process or the machine didn't live to finish.
        StoreLog.SegmentDamaged(Logger, Name, path, segment.Length - whole);
        segment.Damaged = segment.Skipped || !newest;
        if (!newest) return;
        RandomAccess.SetLength(file, whole);
        segment.Length = whole;
    }

    // The sequences no file has any more, deleted or damaged, count as removed: the store holds none of them.
    private void SkipTo(long sequence)
    {
        if (sequence <= _next) return;
        MarkRemoved(_next, sequence - 1);
        _next = sequence;
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The segment holds the file, and Close disposes every segment.")]
    private async ValueTask StartSegmentAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(Location, _next.ToString("D19", CultureInfo.InvariantCulture) + Extension);
        SafeFileHandle file = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous);
        var segment = new Segment(_next, path, file);
        try
        {
            await WriteSignatureAsync(segment, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            file.Dispose();
            throw;
        }
        _segments.Add(segment);
    }

    private static async ValueTask WriteSignatureAsync(Segment segment, CancellationToken cancellationToken)
    {
        await RandomAccess.WriteAsync(segment.File, ZabbixSegmentFormat.Signature.ToArray(), 0, cancellationToken).ConfigureAwait(false);
        segment.Length = ZabbixSegmentFormat.Signature.Length;
    }

    // A commit that failed must not be found by the next start, since its writers were told it failed.
    private void CutOff(Segment segment, int records)
    {
        try
        {
            RandomAccess.SetLength(segment.File, segment.Length);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _next += records;                                                           // its sequences may be on the disk: never given again
            _torn = true;
        }
    }

    // The whole frames of a segment from an offset on. In one known to be damaged, a frame that fails its checksum is passed
    // over as long as the next one is where its length says; in any other it's an error, because the start found it whole.
    private async IAsyncEnumerable<(long Offset, ReadOnlyMemory<byte> Frame)> ReadFramesAsync(Segment segment, long offset, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_window.Length == 0) _window = new byte[ReadWindow];
        while (offset < segment.Length)
        {
            int read = await RandomAccess.ReadAsync(segment.File, _window.AsMemory(0, (int)Math.Min(_window.Length, segment.Length - offset)), offset, cancellationToken).ConfigureAwait(false);
            if (read == 0) yield break;
            int at = 0;
            while (true)
            {
                long length = ZabbixSegmentFormat.FrameLength(_window.AsSpan(at, read - at));
                if (length == 0 && read - at >= ZabbixSegmentFormat.FrameHeader || length > segment.Length - offset - at)
                {
                    if (!segment.Damaged) throw new InvalidDataException($"The file {segment.Path} is damaged at byte {offset + at}.");
                    yield break;
                }
                if (length == 0 || length > read - at)
                {
                    if (at == 0 && length == 0) yield break;                            // the file ends inside a frame's header
                    if (at == 0) _window = new byte[Math.Max(length, ReadWindow)];                            // one frame longer than the window
                    break;
                }
                if (ZabbixSegmentFormat.IsWhole(_window.AsSpan(at, (int)length))) yield return (offset + at, _window.AsMemory(at, (int)length));
                else if (segment.Damaged) segment.Skipped = true;
                else throw new InvalidDataException($"The file {segment.Path} is damaged at byte {offset + at}.");
                at += (int)length;
                if (at == read) break;
            }
            offset += at;
        }
        if (_window.Length > ReadWindow) _window = [];                                  // not kept for one large value
    }

    private void MarkRemoved(long first, long last)
    {
        if (last <= _removedThrough) return;
        int at = 0;
        while (at < _removed.Count && _removed[at].Last < first - 1) at++;
        int until = at;
        while (until < _removed.Count && _removed[until].First <= last + 1)
        {
            first = Math.Min(first, _removed[until].First);
            last = Math.Max(last, _removed[until].Last);
            until++;
        }
        _removed.RemoveRange(at, until - at);
        if (first <= _removedThrough + 1) _removedThrough = last;
        else _removed.Insert(at, (first, last));
    }

    private bool IsRemoved(long sequence)
    {
        if (sequence <= _removedThrough) return true;
        foreach ((long first, long last) in _removed)
        {
            if (sequence < first) return false;
            if (sequence <= last) return true;
        }
        return false;
    }

    // Oldest first and never past one still needed, so a removal outlives the values it names. The newest stays: it takes
    // the next commit, and its name keeps the sequence from starting over.
    private void DeleteRemoved()
    {
        while (_segments.Count > 1 && _segments[0].Last <= _removedThrough)
        {
            _segments[0].File.Dispose();
            File.Delete(_segments[0].Path);
            _segments.RemoveAt(0);
        }
    }

    private long CountIn(long first, long last)
    {
        long count = 0;
        foreach (Segment segment in _segments) count += Math.Max(0, Math.Min(last, segment.Last) - Math.Max(first, segment.First) + 1);
        return count;
    }

    /// <summary>One file: the sequences it holds, how much of it is written, and where some of its frames start.</summary>
    private sealed class Segment(long first, string path, SafeFileHandle file)
    {
        private readonly List<(long First, long Offset)> _index = [];

        public long First { get; } = first;

        public string Path { get; } = path;

        public SafeFileHandle File { get; } = file;

        public long Last { get; private set; } = first - 1;

        public long Length { get; set; }

        /// <summary>Whether a frame that fails its checksum is passed over.</summary>
        public bool Damaged { get; set; }

        /// <summary>Whether one was.</summary>
        public bool Skipped { get; set; }

        public void Add(long sequence, int count, long offset, int length)
        {
            Index(sequence, count, offset);
            Length = offset + length;
        }

        public void Index(long sequence, int count, long offset)
        {
            if (_index.Count == 0 || offset - _index[^1].Offset >= IndexInterval) _index.Add((sequence, offset));
            Last = sequence + count - 1;
        }

        /// <summary>Where to read from to meet <paramref name="sequence"/>: at or before its frame.</summary>
        public long OffsetOf(long sequence)
        {
            int low = 0, high = _index.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_index[middle].First <= sequence) low = middle;
                else high = middle - 1;
            }
            return _index.Count == 0 ? Length : _index[low].Offset;
        }
    }
}
