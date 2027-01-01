// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Logging;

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
/// one, in this process or another, fails with <see cref="IOException"/> at its first use, or at
/// the start of the agent or proxy it belongs to.</para>
/// <para>A commit is one checksummed frame, so a crash or a power cut in the middle of one leaves none of it: the next start
/// drops what is incomplete at the end of the newest file, whose writers were never told it was kept. An acknowledgement is
/// written without a flush of its own, so a power cut can undo the last ones: those values are sent again.</para>
/// <para>A sequence is the value's place in the log, counted from 1, and is never reused, even after the store empties.</para>
/// <para>
/// Any number of threads may write to the store at once; one consumer reads it.
/// </para>
/// </remarks>
public sealed class ZabbixFileStore : ZabbixPersistentStore<ZabbixValue>
{
    /// <summary>How long a segment file grows before the next commit starts another.</summary>
    internal const long DefaultSegmentSize = ZabbixSegmentLog<ZabbixValue, ZabbixValueSegment>.DefaultSegmentSize;

    private readonly ZabbixSegmentLog<ZabbixValue, ZabbixValueSegment> _files;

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
        Location = ZabbixStoreNames.LocationOf(directory, Name);
        _files = new ZabbixSegmentLog<ZabbixValue, ZabbixValueSegment>(Location, Name, Logger, segmentSize);
    }

    /// <summary>Gets the directory that holds this store's files.</summary>
    public string Location { get; }

    /// <inheritdoc/>
    /// <exception cref="IOException">Another store uses the directory, or it can't be read or written.</exception>
    /// <exception cref="InvalidDataException">A file in the directory isn't one of this store's, or was written by a later version of it.</exception>
    protected override ValueTask<int> OpenAsync(CancellationToken cancellationToken) => _files.OpenAsync(cancellationToken);

    /// <inheritdoc/>
    internal override ValueTask OpenAtStartAsync(CancellationToken cancellationToken) => OpenedAsync(cancellationToken);

    /// <inheritdoc/>
    protected override ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<ZabbixValue>> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        return _files.AppendAsync(records, cancellationToken);
    }

    /// <inheritdoc/>
    protected override ValueTask<IReadOnlyList<ZabbixStoreEntry<ZabbixValue>>> LoadAfterAsync(long sequence, int count, CancellationToken cancellationToken)
        => _files.LoadAfterAsync(sequence, count, cancellationToken);

    /// <inheritdoc/>
    protected override ValueTask<int> RemoveAsync(long first, long last, CancellationToken cancellationToken) => _files.RemoveAsync(first, last, cancellationToken);

    /// <summary>Commits what was written, as every durable store does, and then lets go of the files.</summary>
    /// <returns>When the files are closed.</returns>
    protected override async ValueTask DisposeAsyncCore()
    {
        await base.DisposeAsyncCore().ConfigureAwait(false);
        _files.Close();
    }
}
