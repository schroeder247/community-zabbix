// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents a running observation that yields every value the watched items collect, as it is read. Each enumeration is
/// a reader on its own bounded buffer, so a slow reader costs itself dropped values (counted) and never a missed poll.
/// <see cref="Current"/> is the materialised latest state. A watcher stops when it is disposed or when its client is; its
/// readers then end. A reader is registered when its enumerator is
/// created and removed only when that enumerator is disposed (<c>await foreach</c> does both): an enumerator abandoned
/// undisposed keeps its buffer — up to <see cref="ZabbixWatchPlan.MaxItems"/> values — and adds to
/// <see cref="DroppedCount"/> until the watcher is disposed; it never delays a poll.
/// </summary>
/// <remarks>
/// A class, not an interface, as the client and the resources are: a member added later is virtual with a default, which no
/// derived type has to write. <see cref="ZabbixResource.Watch(ZabbixWatchPlan)"/> returns the SDK's own; a test stands in for
/// one by deriving from it, through the protected constructor.
/// <para>
/// The SDK's watcher is thread-safe: any thread may read its state or take a reader, and each reader has one consumer.
/// </para>
/// <para>
/// Dispose it with <c>await using</c>: a poll that has begun runs until then, or until the client is disposed, whether or
/// not anyone reads.
/// </para>
/// </remarks>
public abstract class ZabbixWatcher : IAsyncEnumerable<ZabbixValue>, IAsyncDisposable
{
    /// <summary>Initializes a watcher, for a derived type.</summary>
    protected ZabbixWatcher()
    {
    }

    /// <summary>Gets the plan being observed.</summary>
    public abstract ZabbixWatchPlan Plan { get; }

    /// <summary>Gets the latest value of every item seen so far, by host and key — what a shell shows. A snapshot, replaced once per tick that changed it.</summary>
    public abstract IReadOnlyDictionary<(string HostName, ZabbixItemKey Key), ZabbixValue> Current { get; }

    /// <summary>Gets how many ticks read what they had to read.</summary>
    public abstract long SucceededPollCount { get; }

    /// <summary>Gets how many ticks failed (each logged and skipped; the cadence kept). <see cref="LastPollFailure"/> is the latest one's cause.</summary>
    public abstract long FailedPollCount { get; }

    /// <summary>Gets how many values readers have lost to their buffers' bounds, in total.</summary>
    public abstract long DroppedCount { get; }

    /// <summary>
    /// Gets the exception the latest tick failed with, such as a <see cref="ZabbixApiException"/> whose
    /// <see cref="ZabbixApiException.Kind"/> tells an expired token from a refused permission, or an
    /// <see cref="HttpRequestException"/> for a network that is down; <see langword="null"/> before any tick failed and
    /// again once a tick succeeds.
    /// </summary>
    /// <remarks>It is set before <see cref="FailedPollCount"/> counts the failure, so a reader that sees the count go up sees this failure or a later one.</remarks>
    public abstract Exception? LastPollFailure { get; }

    /// <summary>
    /// Returns a reader that yields every value read from now on, in clock order, until the watcher stops. The first
    /// reader of a watcher whose plan says <see cref="ZabbixWatchPlan.StartsOnFirstReader"/> also gets the first read's
    /// values, because that read begins only once it is attached.
    /// </summary>
    /// <param name="cancellationToken">Ends this reader's wait for its next value; the watcher runs on.</param>
    /// <returns>The reader; dispose it to detach its buffer.</returns>
    public abstract IAsyncEnumerator<ZabbixValue> GetAsyncEnumerator(CancellationToken cancellationToken = default);

    /// <summary>Stops the watcher: it reads no more, and its readers end once they have read what they hold.</summary>
    /// <returns>A task that completes when the poll has ended.</returns>
    public abstract ValueTask DisposeAsync();
}
