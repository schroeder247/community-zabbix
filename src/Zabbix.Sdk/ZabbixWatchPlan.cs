// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What a watcher does: how often it reads, how often it re-reads the item set, and how each reader is buffered. A closed
/// policy record — the buffer strategy is the BCL's own vocabulary
/// (<see cref="System.Threading.Channels.BoundedChannelFullMode"/>), and <c>Wait</c> is refused because a reader must never
/// pace the poll.
/// </summary>
public sealed record ZabbixWatchPlan
{
    /// <summary>Initializes a plan that reads every <paramref name="interval"/>.</summary>
    /// <param name="interval">How often to read what the items collected (every value since the last read, whatever each item's own <c>delay</c>).</param>
    public ZabbixWatchPlan(TimeSpan interval) => Interval = interval;

    /// <summary>Gets how often to read what the items collected: every value since the last read, whatever each item's own <c>delay</c>.</summary>
    public TimeSpan Interval { get; init; }

    /// <summary>How many values each reader holds before its buffer sheds: the most a reader may fall behind.</summary>
    public int MaxItems { get; init; } = 4096;

    /// <summary>What a full reader buffer does; the oldest is shed by default.</summary>
    public System.Threading.Channels.BoundedChannelFullMode FullMode { get; init; } = System.Threading.Channels.BoundedChannelFullMode.DropOldest;

    /// <summary>
    /// How often the watched item set itself is re-read (<c>item.get</c>), to pick up items created since; between
    /// re-reads each tick asks only for the history of the items it knows. One minute by default.
    /// </summary>
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets whether the watcher's first read waits for its first reader. <see langword="false"/> by default: the watcher
    /// reads from <see cref="ZabbixResource.Watch(ZabbixWatchPlan)"/> on, whether or not anyone reads, and a reader gets the
    /// values read once it is attached, so one attached after the first read has ended misses that read's values. When
    /// <see langword="true"/>, the first read begins when the first enumerator is created
    /// (<see cref="ZabbixWatcher.GetAsyncEnumerator(CancellationToken)"/>), so that reader gets every value the watcher
    /// reads, the first read's included, however long its caller took to attach it.
    /// </summary>
    public bool StartsOnFirstReader { get; init; }

    /// <summary>
    /// How late a value may reach the server's history, after a newer value of the same resource was read, and still be
    /// yielded: each tick reads from the newest clock it has seen (never later than the client's clock) minus this. History
    /// is read by clock and the API has no insertion cursor, so a value that arrives later than this (a proxy delivering a
    /// backlog) is not seen by the watcher; <see cref="ZabbixResource.EnumerateHistoryAsync(DateTimeOffset, DateTimeOffset?, CancellationToken)"/>
    /// over the window reads it. One <see cref="Interval"/> when <see langword="null"/>.
    /// </summary>
    public TimeSpan? AllowedLateness { get; init; }
}
