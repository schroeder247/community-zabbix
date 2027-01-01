// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Community.Zabbix.Storage;

/// <summary>
/// The segment files of a durable store, whatever its record is: the backend of <see cref="ZabbixFileStore"/> and of the
/// store an active agent keeps its values in. The store's own loop calls it, one operation at a time.
/// </summary>
/// <typeparam name="T">The record.</typeparam>
/// <typeparam name="TFormat">The record's bytes.</typeparam>
/// <param name="location">The directory of the store's own.</param>
/// <param name="name">The store's name, for the log.</param>
/// <param name="logger">The store's log.</param>
/// <param name="segmentSize">How long a segment file grows before the next commit starts another.</param>
internal sealed class ZabbixSegmentLog<T, TFormat>(string location, string name, ILogger logger, long segmentSize)
    where TFormat : IZabbixSegmentRecord<T>
{
    /// <summary>How long a segment file grows before the next commit starts another.</summary>
    internal const long DefaultSegmentSize = 8L * 1024 * 1024;

    // One index entry for so many bytes of a segment: what a load reads through to find its first record.
    private const int IndexInterval = 64 * 1024;
    private const int ReadWindow = 256 * 1024;
    private const string Extension = ".segment";

    // Only the store's loop, which runs one backend operation at a time, touches these, and disposal after it has ended.
    private readonly List<Segment> _segments = [];                                      // oldest first; the last takes the commits
    private readonly List<(long First, long Last)> _removed = [];                       // above _removedThrough, ascending, apart
    private readonly ArrayBufferWriter<byte> _frame = new();
    private byte[] _window = [];
    private SafeFileHandle? _lock;
    private long _removedThrough;
    private long _next = 1;
    private bool _torn;                                                                 // a failed commit could not be cut off: the next starts a file

    /// <summary>Opens the files there are, or starts the first, and takes the directory's lock.</summary>
    /// <returns>How many records the files hold.</returns>
    /// <exception cref="IOException">Another store uses the directory, or it can't be read or written.</exception>
    /// <exception cref="InvalidDataException">A file in the directory isn't one of this store's, or was written by a later version of it.</exception>
    public async ValueTask<int> OpenAsync(CancellationToken cancellationToken)
    {
        Close();                                                                        // an earlier attempt that failed on the way
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(location);
        else Directory.CreateDirectory(location, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _lock = File.OpenHandle(Path.Combine(location, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var files = new List<(long First, string Path)>();
        foreach (string path in Directory.EnumerateFiles(location, "*" + Extension))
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

    /// <summary>Appends one commit and flushes it to the disk.</summary>
    /// <returns>The records' sequences.</returns>
    public async ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<T>> records, CancellationToken cancellationToken)
    {
        _frame.ResetWrittenCount();
        ZabbixSegmentFormat.WriteAppend<T, TFormat>(_frame, _next, records);
        // Only past a file that holds a value: a file is named after its first sequence, so the one after a file that holds none,
        // or only removals, would have that file's name and be written over it.
        if (_torn || (_segments[^1].HasRecords && _segments[^1].Length + _frame.WrittenCount > segmentSize))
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

    /// <summary>Reads up to <paramref name="count"/> records after <paramref name="sequence"/>, oldest first.</summary>
    public async ValueTask<IReadOnlyList<ZabbixStoreEntry<T>>> LoadAfterAsync(long sequence, int count, CancellationToken cancellationToken)
    {
        long after = Math.Max(sequence, _removedThrough);
        var loaded = new List<ZabbixStoreEntry<T>>();
        foreach (Segment segment in _segments)
        {
            if (loaded.Count >= count) break;
            if (segment.Last <= after) continue;
            await foreach ((long _, ReadOnlyMemory<byte> frame) in ReadFramesAsync(segment, segment.OffsetOf(after + 1), cancellationToken).ConfigureAwait(false))
            {
                if (ZabbixSegmentFormat.TryReadRemove(frame.Span, out _, out _)) continue;
                ZabbixSegmentFormat.ReadRecords<T, TFormat>(frame.Span, candidate => candidate > after && !IsRemoved(candidate), loaded, count);
                if (loaded.Count >= count) break;
            }
        }
        return loaded;
    }

    /// <summary>Marks a range as removed, and deletes the files nothing is left in.</summary>
    /// <returns>How many records that removed.</returns>
    public async ValueTask<int> RemoveAsync(long first, long last, CancellationToken cancellationToken)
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

    /// <summary>Lets go of the files; <see cref="OpenAsync"/> opens them again.</summary>
    public void Close()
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
        int signature = TFormat.Signature.Length;
        SkipTo(first);
        if (segment.Length < signature || (newest && await IsZerosAsync(segment, cancellationToken).ConfigureAwait(false)))
        {
            // Made and never written: the process ended between the two, or a power cut kept the file's length and not its bytes.
            // Either way no commit in it was confirmed, because a commit's flush covers the signature too.
            RandomAccess.SetLength(file, 0);
            await WriteSignatureAsync(segment, cancellationToken).ConfigureAwait(false);
            return;
        }
        byte[] start = new byte[signature];
        await RandomAccess.ReadAsync(file, start, 0, cancellationToken).ConfigureAwait(false);
        if (!start.AsSpan().SequenceEqual(TFormat.Signature)) throw new InvalidDataException($"The file {path} is not a segment this version of the store reads.");

        long whole = signature;
        segment.Damaged = true;                                                         // until it has been read through: a bad frame is passed over
        await foreach ((long offset, ReadOnlyMemory<byte> frame) in ReadFramesAsync(segment, signature, cancellationToken).ConfigureAwait(false))
        {
            if (offset != whole) StoreLog.SegmentDamaged(logger, name, path, offset - whole);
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
        StoreLog.SegmentDamaged(logger, name, path, segment.Length - whole);
        segment.Damaged = segment.Skipped || !newest;
        if (!newest) return;
        RandomAccess.SetLength(file, whole);
        segment.Length = whole;
    }

    private async ValueTask<bool> IsZerosAsync(Segment segment, CancellationToken cancellationToken)
    {
        if (_window.Length == 0) _window = new byte[ReadWindow];
        for (long offset = 0; offset < segment.Length;)
        {
            int read = await RandomAccess.ReadAsync(segment.File, _window, offset, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (_window.AsSpan(0, read).ContainsAnyExcept((byte)0)) return false;
            offset += read;
        }
        return true;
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
        string path = Path.Combine(location, _next.ToString("D19", CultureInfo.InvariantCulture) + Extension);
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
        await RandomAccess.WriteAsync(segment.File, TFormat.Signature.ToArray(), 0, cancellationToken).ConfigureAwait(false);
        segment.Length = TFormat.Signature.Length;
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

        /// <summary>Whether a commit was ever kept in it, removed since or not.</summary>
        public bool HasRecords => Last >= First;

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
