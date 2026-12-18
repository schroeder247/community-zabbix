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

    /// <summary>Reads and shapes the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record; the default when none matches.</returns>
    public async Task<TResult?> FirstOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [TResult first, ..] ? first : default;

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
