// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// The server's queue of overdue items as a query: <c>zabbix.Queue.Where(q =&gt; q.Delay &gt;= TimeSpan.FromMinutes(5)).CountAsync()</c>
/// counts with <c>zabbix.stats</c>, <c>Take(100).ToListAsync()</c> lists the most overdue with <c>queue.get</c>, and
/// <c>CountByAsync(q =&gt; q.Proxy)</c> counts each proxy's overdue items by delay. Nothing is sent until a method that
/// ends in <c>Async</c> runs.
/// </summary>
/// <example>
/// <code language="csharp">
/// int late = await wire.Queue.Where(q =&gt; q.Delay &gt;= TimeSpan.FromMinutes(10)).CountAsync();
/// IReadOnlyList&lt;ZabbixQueuedItem&gt; worst = await wire.Queue.Take(20).ToListAsync();
/// </code>
/// </example>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Zabbix names it the queue: it is the server's queue of overdue items, not a collection type.")]
public sealed class ZabbixQueue
{
    private readonly ZabbixWireClient _client;
    private readonly int? _limit;

    /// <summary>Initializes a query of the queue that <paramref name="client"/> reads, for a client a test substitutes; <see cref="ZabbixWireClient.Queue"/> makes one too.</summary>
    /// <param name="client">The wire client whose queue methods the query calls.</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is <see langword="null"/>.</exception>
    public ZabbixQueue(ZabbixWireClient client)
        : this(client ?? throw new ArgumentNullException(nameof(client)), null)
    {
    }

    private ZabbixQueue(ZabbixWireClient client, int? limit) => (_client, _limit) = (client, limit);

    /// <summary>Keeps the items overdue by as long as <paramref name="predicate"/> states, to count them.</summary>
    /// <param name="predicate">The condition on an item's delay.</param>
    /// <returns>A count of those items; the server counts a delay range, and lists none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="predicate"/> returns <see langword="null"/>, or the server can't count by its condition.</exception>
    public ZabbixQueueRange Where(Func<ZabbixQueueWhere, ZabbixCondition<ZabbixQueuedItem>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ZabbixCondition<ZabbixQueuedItem> condition = predicate(ZabbixQueueWhere.Instance) ?? throw new ArgumentException("The condition is null.", nameof(predicate));
        return new(_client, condition.State);
    }

    /// <summary>At most <paramref name="count"/> items: <c>queue.get</c>'s <c>limit</c>, the most overdue first.</summary>
    /// <param name="count">The most items to list; at least 1.</param>
    /// <returns>The limited queue.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1.</exception>
    public ZabbixQueue Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return new(_client, _limit is { } limit ? Math.Min(limit, count) : count);
    }

    /// <summary><c>queue.get</c> in detail: the most overdue items, up to the query's <c>Take</c> (500 without one).</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The items, most overdue first.</returns>
    public async Task<IReadOnlyList<ZabbixQueuedItem>> ToListAsync(CancellationToken cancellationToken = default)
        => (await ToDetailsAsync(cancellationToken).ConfigureAwait(false)).Items;

    /// <summary><c>queue.get</c> in detail: the most overdue items, up to the query's <c>Take</c> (500 without one), and how many there are in all.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The items and the total.</returns>
    public Task<ZabbixQueueDetails> ToDetailsAsync(CancellationToken cancellationToken = default)
        => _client.GetQueueDetailsAsync(_limit ?? DefaultLimit, cancellationToken);

    /// <summary>How many items are overdue: <c>zabbix.stats</c> with <c>type: queue</c>, at least 6 seconds late, as the server counts by default.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count.</returns>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> items are overdue: use <see cref="LongCountAsync(CancellationToken)"/>.</exception>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default) => checked((int)await LongCountAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>How many items are overdue, as a 64-bit integer: <c>zabbix.stats</c> with <c>type: queue</c>, at least 6 seconds late, as the server counts by default.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count.</returns>
    public Task<long> LongCountAsync(CancellationToken cancellationToken = default) => _client.GetQueueSizeAsync(null, null, cancellationToken);

    /// <summary><c>queue.get</c> as an overview: the overdue items counted by delay, for each item type or each proxy.</summary>
    /// <param name="key">What to count by: <c>q =&gt; q.ItemType</c> or <c>q =&gt; q.Proxy</c>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>One row for each item type or proxy that has overdue items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    public Task<IReadOnlyList<ZabbixQueueDelays>> CountByAsync(Func<ZabbixQueueGrouping, ZabbixQueueOverview> key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _client.GetQueueAsync(key(ZabbixQueueGrouping.Instance), cancellationToken);
    }

    /// <summary>The frontend's default for the queue's details: 500 items.</summary>
    private const int DefaultLimit = 500;
}
