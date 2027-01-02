// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;

namespace Community.Zabbix;

/// <summary>
/// The server's queue, kept to a delay range: <c>zabbix.stats</c> with <c>type: queue</c> and its <c>from</c> and
/// <c>to</c>. The server counts such a range and lists none, so this has only the counts.
/// </summary>
public sealed class ZabbixQueueRange
{
    private readonly ZabbixWireClient _client;
    private readonly ZabbixConditionState _condition;

    internal ZabbixQueueRange(ZabbixWireClient client, ZabbixConditionState condition)
    {
        // lowered now, so a condition the server can't send throws at the Where that states it
        _ = ZabbixLoweredQuery.Lower(condition);
        (_client, _condition) = (client, condition);
    }

    /// <summary>Narrows the range: a second <c>Where</c> ANDs with the first.</summary>
    /// <param name="predicate">The condition on an item's delay.</param>
    /// <returns>The narrower range.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="predicate"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="predicate"/> returns <see langword="null"/>, or the server can't count by its condition.</exception>
    public ZabbixQueueRange Where(Func<ZabbixQueueWhere, ZabbixCondition<ZabbixQueuedItem>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ZabbixCondition<ZabbixQueuedItem> condition = predicate(ZabbixQueueWhere.Instance) ?? throw new ArgumentException("The condition is null.", nameof(predicate));
        return new(_client, ZabbixConditionState.And(_condition, condition.State));
    }

    /// <summary>How many items are overdue by as long as the range states.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when the range is empty.</returns>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> items are overdue: use <see cref="LongCountAsync(CancellationToken)"/>.</exception>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default) => checked((int)await LongCountAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>How many items are overdue by as long as the range states, as a 64-bit integer.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when the range is empty.</returns>
    public Task<long> LongCountAsync(CancellationToken cancellationToken = default)
    {
        if (ZabbixLoweredQuery.Lower(_condition) is not { } lowered) return Task.FromResult(0L);
        long? from = lowered.Parameters.Bound("from"), to = lowered.Parameters.Bound("to");
        if (from is { } f && to is { } t && t <= f) return Task.FromResult(0L);
        return _client.GetQueueSizeAsync(from is { } a ? TimeSpan.FromSeconds(Math.Max(a, 0)) : null, to is { } b ? TimeSpan.FromSeconds(Math.Max(b, 0)) : null, cancellationToken);
    }

    /// <summary>Whether any item is overdue by as long as the range states.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether one is.</returns>
    public async Task<bool> AnyAsync(CancellationToken cancellationToken = default) => await LongCountAsync(cancellationToken).ConfigureAwait(false) > 0;

    /// <summary>Unsupported: the server counts a delay range and lists none.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(RangeList, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<IReadOnlyList<ZabbixQueuedItem>> ToListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(RangeList);

    private const string RangeList = "Zabbix counts a delay range and lists none: use CountAsync, or Queue.Take(n).ToListAsync() for the most overdue items.";

    /// <summary>The range, for a debugger.</summary>
    /// <returns>The condition.</returns>
    public override string ToString() => _condition.ToString();
}
