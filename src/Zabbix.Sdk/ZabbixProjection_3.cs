// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents a typed query whose records are shaped in .NET after the call (<see cref="ZabbixQuery{TRecord, TWhere, TSort, TParameters}.Select"/>).
/// Only <see cref="Take"/> and the terminal methods follow, so a <c>where</c> after <c>select</c> doesn't compile.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TParameters">The get's parameters.</typeparam>
/// <typeparam name="TResult">What each record becomes.</typeparam>
public sealed class ZabbixProjection<TRecord, TParameters, TResult>
    where TParameters : class
{
    private readonly IZabbixProjectionSource<TRecord, TParameters> _query;
    private readonly IReadOnlyList<string>? _output;
    private readonly Func<TRecord, TResult> _shape;
    private readonly int? _limit;

    internal ZabbixProjection(IZabbixProjectionSource<TRecord, TParameters> query, IReadOnlyList<string>? output, Func<TRecord, TResult> shape, int? limit)
        => (_query, _output, _shape, _limit) = (query, output, shape, limit);

    /// <summary>At most <paramref name="count"/> records: <c>limit</c>. Two <c>Take</c> keep the smaller.</summary>
    /// <param name="count">The most records to read; at least 1.</param>
    /// <returns>The limited query.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1.</exception>
    public ZabbixProjection<TRecord, TParameters, TResult> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return new(_query, _output, _shape, _limit is { } limit ? Math.Min(limit, count) : count);
    }

    /// <summary>The parameters this query sends, for a test or a log.</summary>
    /// <returns>The parameters; <see langword="null"/> when no record can match, and no call will be made.</returns>
    public TParameters? ToParameters() => _query.ToParameters(_output, _limit);

    /// <summary>Reads and shapes the records: one <c>.get</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records, in the order the server answered them; empty when none matches.</returns>
    public async Task<IReadOnlyList<TResult>> ToListAsync(CancellationToken cancellationToken = default)
        => ToParameters() is { } parameters ? [.. (await _query.GetAsync(parameters, cancellationToken).ConfigureAwait(false)).Select(_shape)] : [];

    /// <summary>Reads and shapes the records into a dictionary by a key of each: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <param name="keySelector">The key of a shaped record.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TResult>> ToDictionaryAsync<TKey>(Func<TResult, TKey> keySelector, CancellationToken cancellationToken = default)
        where TKey : notnull
        => ToDictionaryAsync(keySelector, null, cancellationToken);

    /// <summary>Reads and shapes the records into a dictionary by a key of each, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <param name="keySelector">The key of a shaped record.</param>
    /// <param name="comparer">Compares the keys; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TResult>> ToDictionaryAsync<TKey>(Func<TResult, TKey> keySelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        return ToDictionaryAsync(keySelector, static item => item, comparer, cancellationToken);
    }

    /// <summary>Reads and shapes the records into a dictionary of a value of each by a key of each: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <typeparam name="TElement">The value.</typeparam>
    /// <param name="keySelector">The key of a shaped record.</param>
    /// <param name="elementSelector">The value of a shaped record.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The values by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TElement>> ToDictionaryAsync<TKey, TElement>(Func<TResult, TKey> keySelector, Func<TResult, TElement> elementSelector, CancellationToken cancellationToken = default)
        where TKey : notnull
        => ToDictionaryAsync(keySelector, elementSelector, null, cancellationToken);

    /// <summary>Reads and shapes the records into a dictionary of a value of each by a key of each, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <typeparam name="TElement">The value.</typeparam>
    /// <param name="keySelector">The key of a shaped record.</param>
    /// <param name="elementSelector">The value of a shaped record.</param>
    /// <param name="comparer">Compares the keys; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The values by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TElement>> ToDictionaryAsync<TKey, TElement>(Func<TResult, TKey> keySelector, Func<TResult, TElement> elementSelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        return ReadDictionaryAsync(keySelector, elementSelector, comparer, cancellationToken);
    }

    /// <summary>Reads and shapes the records into a set: one <c>.get</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records.</returns>
    public Task<IReadOnlySet<TResult>> ToHashSetAsync(CancellationToken cancellationToken = default) => ToHashSetAsync(null, cancellationToken);

    /// <summary>Reads and shapes the records into a set, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <param name="comparer">Compares the shaped records; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records.</returns>
    public async Task<IReadOnlySet<TResult>> ToHashSetAsync(IEqualityComparer<TResult>? comparer, CancellationToken cancellationToken = default)
        => (await ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(comparer);

    private async Task<IReadOnlyDictionary<TKey, TElement>> ReadDictionaryAsync<TKey, TElement>(Func<TResult, TKey> keySelector, Func<TResult, TElement> elementSelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken)
        where TKey : notnull
        => (await ToListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(keySelector, elementSelector, comparer);

    /// <summary>Reads and shapes the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record; the default when none matches.</returns>
    public async Task<TResult?> FirstOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [var first, ..] ? first : default;

    /// <summary>Reads and shapes the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record, which is <see langword="null"/> when the record's shape is.</returns>
    /// <exception cref="InvalidOperationException">No record matches.</exception>
    public async Task<TResult> FirstAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [var first, ..] ? first : throw new InvalidOperationException("No record matches the query.");

    /// <summary>Reads and shapes the one record that matches, with <c>limit: 2</c> so that a second one shows.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record; the default when none matches.</returns>
    /// <exception cref="InvalidOperationException">More than one record matches.</exception>
    public async Task<TResult?> SingleOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(2).ToListAsync(cancellationToken).ConfigureAwait(false) switch
        {
            [] => default,
            [var one] => one,
            _ => throw new InvalidOperationException("More than one record matches the query."),
        };

    /// <summary>Reads and shapes the one record that matches, with <c>limit: 2</c> so that a second one shows.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record, which is <see langword="null"/> when the record's shape is.</returns>
    /// <exception cref="InvalidOperationException">No record, or more than one, matches.</exception>
    public async Task<TResult> SingleAsync(CancellationToken cancellationToken = default)
        => await Take(2).ToListAsync(cancellationToken).ConfigureAwait(false) switch
        {
            [var one] => one,
            [] => throw new InvalidOperationException("No record matches the query."),
            _ => throw new InvalidOperationException("More than one record matches the query."),
        };

    /// <summary>
    /// How many records the query returns: <c>countOutput</c>, which Zabbix counts without sending them, and no more than
    /// <see cref="Take"/> allows. The shape plays no part: no record is read.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> records match: use <see cref="LongCountAsync(CancellationToken)"/>.</exception>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default) => checked((int)await LongCountAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// How many records the query returns, as a 64-bit integer: <c>countOutput</c>, which Zabbix counts without sending them, and no more than
    /// <see cref="Take"/> allows. The shape plays no part: no record is read.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    public Task<long> LongCountAsync(CancellationToken cancellationToken = default) => _query.LongCountAsync(_limit, cancellationToken);

    /// <summary>Whether any record matches, with <c>limit: 1</c>. The record is read and not shaped.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether one does.</returns>
    public async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
        => Take(1).ToParameters() is { } parameters && (await _query.GetAsync(parameters, cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>Reads the shaped records for <c>await foreach</c>: page by page where the client pages the get, as the query reads them.</summary>
    /// <param name="cancellationToken">Stops the next request.</param>
    /// <returns>The shaped records.</returns>
    public IAsyncEnumerator<TResult> GetAsyncEnumerator(CancellationToken cancellationToken = default) => AsAsyncEnumerable(cancellationToken).GetAsyncEnumerator(cancellationToken);

    /// <summary>The explicit step to .NET's own LINQ over the shaped records, read as <c>await foreach</c> reads them.</summary>
    /// <param name="cancellationToken">Stops the next request.</param>
    /// <returns>The shaped records.</returns>
    public IAsyncEnumerable<TResult> AsAsyncEnumerable(CancellationToken cancellationToken = default)
        => ToParameters() is { } parameters ? _query.EnumerateAsync(parameters, cancellationToken).Select(_shape) : AsyncEnumerable.Empty<TResult>();
}
