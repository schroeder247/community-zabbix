// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Community.Zabbix;

/// <summary>
/// Represents a typed <c>.get</c> over <typeparamref name="TRecord"/>, built with LINQ's method names and sent as one
/// request (ADR 0032). Each method returns a new query; nothing is sent until a terminal method (<see cref="ToListAsync"/>,
/// <see cref="CountAsync(CancellationToken)"/>, <c>await foreach</c>) runs.
/// </summary>
/// <remarks>
/// <para>
/// The query is not <see cref="IQueryable{T}"/>, <see cref="IEnumerable{T}"/> or <see cref="IAsyncEnumerable{T}"/>, on
/// purpose: an operator Zabbix can't do doesn't fall back to LINQ to Objects, it fails to compile.
/// <see cref="AsAsyncEnumerable"/> is the explicit step to .NET's own LINQ over the records read.
/// </para>
/// <para>
/// <typeparamref name="TWhere"/> holds what the get can filter, search and select by, and <typeparamref name="TSort"/>
/// what it can sort by, so a lambda sees only what Zabbix can do with it. The query lowers to the get's own
/// <typeparamref name="TParameters"/> and runs through the client's <c>ListAsync</c>, so retry, telemetry and tests see an
/// ordinary get.
/// </para>
/// </remarks>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TWhere">The get's conditions: the parameter of <see cref="Where"/>.</typeparam>
/// <typeparam name="TSort">The get's sortable fields: the parameter of <see cref="OrderBy"/>.</typeparam>
/// <typeparam name="TParameters">The get's parameters, which the query fills.</typeparam>
/// <example>
/// <code language="csharp">
/// var web =
///     from h in zabbix.Hosts
///     where h.Status == ZabbixHostStatus.Enabled &amp;&amp; h.VisibleName.Contains("web")
///     orderby h.VisibleName
///     select new { h.HostId, h.VisibleName };
///
/// foreach (var host in await web.Take(10).ToListAsync())
///     Console.WriteLine(host.VisibleName);
/// </code>
/// </example>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Not a collection: the query's name is what it is.")]
public sealed class ZabbixQuery<TRecord, TWhere, TSort, TParameters> : IZabbixProjectionSource<TRecord, TParameters>
    where TParameters : class
{
    private readonly ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> _source;

    /// <summary>The client the query reads through, for a generated read the get alone has (<c>CountByObjectAsync</c>).</summary>
    internal object Client => _source.Client;

    /// <summary>Whether the query states a condition, for a generated action that must not reach every record.</summary>
    internal bool Conditioned => _condition is not null;
    private readonly ZabbixConditionState? _condition;
    private readonly IReadOnlyList<ZabbixSort<TRecord>> _order;
    private readonly int? _limit;
    private readonly IReadOnlyList<Action<TParameters>> _configure;
    private readonly ZabbixBatchOptions? _batch;

    /// <summary>How the query's actions split their calls: the query's own options, else the client's (<see cref="ZabbixClientOptions.Batch"/>).</summary>
    internal ZabbixBatchOptions? Batch => _batch;

    internal ZabbixQuery(ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> source)
        : this(source, null, [], null, [], null)
    {
    }

    private ZabbixQuery(ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> source, ZabbixConditionState? condition,
        IReadOnlyList<ZabbixSort<TRecord>> order, int? limit, IReadOnlyList<Action<TParameters>> configure, ZabbixBatchOptions? batch)
        => (_source, _condition, _order, _limit, _configure, _batch) = (source, condition, order, limit, configure, batch);

    /// <summary>Keeps the records <paramref name="predicate"/> states. A second <c>Where</c> ANDs with the first.</summary>
    /// <param name="predicate">The condition, over what the get can filter, search and select by.</param>
    /// <returns>The query with the condition.</returns>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown here, before any call.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Where(Func<TWhere, ZabbixCondition<TRecord>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ZabbixCondition<TRecord> next = predicate(_source.Where) ?? throw new ArgumentException("The condition is null.", nameof(predicate));
        ZabbixConditionState condition = _condition is null ? next.State : ZabbixConditionState.And(_condition, next.State);
        // lowered now, so the exception points at this Where and not at a request sent later
        _ = ZabbixLoweredQuery.Lower(condition);
        return new(_source, condition, _order, _limit, _configure, _batch);
    }

    /// <summary>Sorts by a field, lowest first: <c>sortfield</c>, <c>sortorder</c>. Replaces any earlier sort.</summary>
    /// <param name="field">The field, of those the get sorts by.</param>
    /// <returns>The sorted query.</returns>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> OrderBy(Func<TSort, ZabbixField<TRecord>> field) => Order(field, ListSortDirection.Ascending, then: false);

    /// <summary>Sorts by a field, highest first. Replaces any earlier sort.</summary>
    /// <param name="field">The field, of those the get sorts by.</param>
    /// <returns>The sorted query.</returns>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> OrderByDescending(Func<TSort, ZabbixField<TRecord>> field) => Order(field, ListSortDirection.Descending, then: false);

    /// <summary>Sorts ties by another field, lowest first.</summary>
    /// <param name="field">The field, of those the get sorts by.</param>
    /// <returns>The sorted query.</returns>
    /// <exception cref="InvalidOperationException">The query isn't sorted yet.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> ThenBy(Func<TSort, ZabbixField<TRecord>> field) => Order(field, ListSortDirection.Ascending, then: true);

    /// <summary>Sorts ties by another field, highest first.</summary>
    /// <param name="field">The field, of those the get sorts by.</param>
    /// <returns>The sorted query.</returns>
    /// <exception cref="InvalidOperationException">The query isn't sorted yet.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> ThenByDescending(Func<TSort, ZabbixField<TRecord>> field) => Order(field, ListSortDirection.Descending, then: true);

    /// <summary>At most <paramref name="count"/> records: <c>limit</c>. Two <c>Take</c> keep the smaller.</summary>
    /// <param name="count">The most records to read; at least 1.</param>
    /// <returns>The limited query.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is below 1, which Zabbix 7.x reads as no limit.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return new(_source, _condition, _order, _limit is { } limit ? Math.Min(limit, count) : count, _configure, _batch);
    }

    /// <summary>
    /// Splits the query's actions (<c>DeleteAsync</c>, <c>UpdateAsync</c>, <c>MassAddAsync</c> and the rest) into calls of
    /// at most <paramref name="batchSize"/> records, one after another; 1 acts on one record a call. Without it an action
    /// sends one call, unless the client's <see cref="ZabbixClientOptions.Batch"/> says otherwise. Reads are not split.
    /// </summary>
    /// <param name="batchSize">The most records one call acts on; at least 1.</param>
    /// <returns>The query with the batch size.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> is below 1.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> WithBatchSize(int batchSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        return WithBatchOptions(options => options.BatchSize = batchSize);
    }

    /// <summary>
    /// Lets up to <paramref name="maxDegreeOfParallelism"/> of the query's action batches be in flight at once
    /// (<see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/>). It needs a batch size: without one, an action is one call.
    /// </summary>
    /// <param name="maxDegreeOfParallelism">The most batches at once; at least 1.</param>
    /// <returns>The query with the limit.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is below 1.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> WithMaxDegreeOfParallelism(int maxDegreeOfParallelism)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDegreeOfParallelism, 1);
        return WithBatchOptions(options => options.MaxDegreeOfParallelism = maxDegreeOfParallelism);
    }

    /// <summary>
    /// Sets what the query's actions do after the server refuses a batch (<see cref="ZabbixBatchOptions.FailurePolicy"/>):
    /// <see cref="ZabbixBatchFailurePolicy.Stop"/>, the default, or <see cref="ZabbixBatchFailurePolicy.Continue"/>,
    /// <see cref="ZabbixBatchFailurePolicy.Bisect"/>, <see cref="ZabbixBatchFailurePolicy.RetryIndividually"/>.
    /// </summary>
    /// <param name="failurePolicy">The policy.</param>
    /// <returns>The query with the policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="failurePolicy"/> isn't one of the policies.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> WithBatchFailurePolicy(ZabbixBatchFailurePolicy failurePolicy)
    {
        if (!Enum.IsDefined(failurePolicy)) throw new ArgumentOutOfRangeException(nameof(failurePolicy), failurePolicy, "Use Stop, Continue, Bisect or RetryIndividually.");
        return WithBatchOptions(options => options.FailurePolicy = failurePolicy);
    }

    /// <summary>
    /// Sets how the query's actions split their calls, starting from the query's earlier options:
    /// <c>WithBatchOptions(o => { o.BatchSize = 100; o.MaxDegreeOfParallelism = 4; })</c>.
    /// </summary>
    /// <param name="configure">Sets <see cref="ZabbixBatchOptions.BatchSize"/>, <see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/> and <see cref="ZabbixBatchOptions.FailurePolicy"/>.</param>
    /// <returns>The query with the options.</returns>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> WithBatchOptions(Action<ZabbixBatchOptions> configure)
        => new(_source, _condition, _order, _limit, _configure, ZabbixBatchOptions.From(_batch, configure));

    /// <summary>Sets how the query's actions split their calls, replacing the query's earlier options.</summary>
    /// <param name="options">The options; the query keeps a copy.</param>
    /// <returns>The query with the options.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The <see cref="ZabbixBatchOptions.BatchSize"/> or <see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/> of <paramref name="options"/> is below 1.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> WithBatchOptions(ZabbixBatchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.BatchSize is < 1) throw new ArgumentOutOfRangeException(nameof(options), options.BatchSize, "BatchSize must be at least 1.");
        if (options.MaxDegreeOfParallelism < 1) throw new ArgumentOutOfRangeException(nameof(options), options.MaxDegreeOfParallelism, "MaxDegreeOfParallelism must be at least 1.");
        return new(_source, _condition, _order, _limit, _configure, options.Clone());
    }

    /// <summary>
    /// Sets what the query doesn't model on the get's parameters, after the query has filled them: an option
    /// (<c>selectInterfaces</c>, <c>editable</c>, <c>limitSelects</c>) or a parameter a newer Zabbix takes. Several
    /// <c>Configure</c> run in order.
    /// </summary>
    /// <param name="configure">Sets the parameters.</param>
    /// <returns>The query with the setting.</returns>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Configure(Action<TParameters> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return new(_source, _condition, _order, _limit, [.. _configure, configure], _batch);
    }

    /// <summary>
    /// Reads only the fields <paramref name="selector"/> uses (<c>output</c>), and shapes each record in .NET. The body may
    /// call anything: only its reads of the record's properties are sent. A body that uses the whole record sends
    /// <c>extend</c>.
    /// </summary>
    /// <typeparam name="TResult">What each record becomes.</typeparam>
    /// <param name="selector">Shapes a record.</param>
    /// <returns>The projected query.</returns>
    /// <remarks>A property a <c>select</c> option fills, such as a host's <c>HostGroups</c>, sets that option to
    /// <c>extend</c>, as <see cref="Include"/> does.</remarks>
    /// <exception cref="NotSupportedException">The body reads a property that neither <c>output</c> nor a <c>select</c>
    /// option returns.</exception>
    public ZabbixProjection<TRecord, TParameters, TResult> Select<TResult>(Expression<Func<TRecord, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        var reads = new FieldReads(selector.Parameters[0]);
        reads.Visit(selector.Body);
        ZabbixQuery<TRecord, TWhere, TSort, TParameters> query = this;
        List<string>? output = reads.Whole ? null : [];
        foreach (string property in reads.Read)
        {
            if (_source.WireOf(property) is { } wire) output?.Add(wire);
            else query = query.Including(property);
        }
        return new(query, output, selector.Compile(preferInterpretation: !RuntimeFeature.IsDynamicCodeCompiled), null);
    }

    /// <summary>
    /// Reads a property a <c>select</c> option fills along with each record, every field of it: <c>Include(h =&gt;
    /// h.HostGroups)</c> sets <c>selectHostGroups</c> to <c>extend</c>. For fewer fields, or a count, set the option with
    /// <see cref="Configure"/>.
    /// </summary>
    /// <param name="property">The property, such as <c>h =&gt; h.HostGroups</c>.</param>
    /// <returns>The query with the option set.</returns>
    /// <exception cref="ArgumentException"><paramref name="property"/> isn't a property of the record that a <c>select</c>
    /// option of the get fills.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Include(Expression<Func<TRecord, object?>> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        Expression body = property.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : property.Body;
        if (body is not MemberExpression member || member.Expression != property.Parameters[0])
            throw new ArgumentException("Name one property of the record, such as h => h.HostGroups.", nameof(property));
        try
        {
            return Including(member.Member.Name);
        }
        catch (NotSupportedException unsupported)
        {
            throw new ArgumentException(unsupported.Message, nameof(property), unsupported);
        }
    }

    /// <summary>The parameters this query sends, for a test or a log.</summary>
    /// <returns>The parameters; <see langword="null"/> when no record can match, and no call will be made.</returns>
    public TParameters? ToParameters() => ToParameters(null, null);

    /// <summary>Reads the records: one <c>.get</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records, in the order the server answered them; empty when none matches.</returns>
    public async Task<IReadOnlyList<TRecord>> ToListAsync(CancellationToken cancellationToken = default)
        => ToParameters() is { } parameters ? await _source.Get(parameters, cancellationToken).ConfigureAwait(false) : [];

    /// <summary>Reads the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record; the default when none matches.</returns>
    public async Task<TRecord?> FirstOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [TRecord first, ..] ? first : default;

    /// <summary>Reads the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record.</returns>
    /// <exception cref="InvalidOperationException">No record matches.</exception>
    public async Task<TRecord> FirstAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [TRecord first, ..] ? first : throw new InvalidOperationException("No record matches the query.");

    /// <summary>Reads the one record that matches, with <c>limit: 2</c> so that a second one shows.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record; the default when none matches.</returns>
    /// <exception cref="InvalidOperationException">More than one record matches.</exception>
    public async Task<TRecord?> SingleOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(2).ToListAsync(cancellationToken).ConfigureAwait(false) switch
        {
            [] => default,
            [TRecord one] => one,
            _ => throw new InvalidOperationException("More than one record matches the query."),
        };

    /// <summary>Reads the one record that matches, with <c>limit: 2</c> so that a second one shows.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record.</returns>
    /// <exception cref="InvalidOperationException">No record, or more than one, matches.</exception>
    public async Task<TRecord> SingleAsync(CancellationToken cancellationToken = default)
        => await Take(2).ToListAsync(cancellationToken).ConfigureAwait(false) switch
        {
            [TRecord one] => one,
            [] => throw new InvalidOperationException("No record matches the query."),
            _ => throw new InvalidOperationException("More than one record matches the query."),
        };

    /// <summary>
    /// How many records the query returns: <c>countOutput</c>, which Zabbix counts without sending them, and no more than
    /// <see cref="Take"/> allows, so <c>Take(10).CountAsync()</c> is at most 10, as the count of the list it reads is.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> records match: use <see cref="LongCountAsync(CancellationToken)"/>.</exception>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default) => checked((int)await LongCountAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// How many records the query returns, as a 64-bit integer: <c>countOutput</c>, which Zabbix counts without sending them, and no more than
    /// <see cref="Take"/> allows, so <c>Take(10).LongCountAsync()</c> is at most 10, as the count of the list it reads is.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    public async Task<long> LongCountAsync(CancellationToken cancellationToken = default)
    {
        Func<TParameters, CancellationToken, Task<long>> count = _source.Count ?? throw new NotSupportedException("This get can't count (it has no countOutput).");
        // Zabbix counts every match whatever limit the call carries (the limit applies to the one row the count is), so the
        // count is asked without it and held to it here.
        if (new ZabbixQuery<TRecord, TWhere, TSort, TParameters>(_source, _condition, _order, null, _configure, _batch).ToParameters() is not { } parameters) return 0;
        long matches = await count(parameters, cancellationToken).ConfigureAwait(false);
        return _limit is { } limit ? Math.Min(matches, limit) : matches;
    }

    /// <summary>Whether any record matches, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether one does.</returns>
    public async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
        => (await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>Reads the records into a dictionary by a key of each: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <param name="keySelector">The key of a record, such as its id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TRecord>> ToDictionaryAsync<TKey>(Func<TRecord, TKey> keySelector, CancellationToken cancellationToken = default)
        where TKey : notnull
        => ToDictionaryAsync(keySelector, null, cancellationToken);

    /// <summary>Reads the records into a dictionary by a key of each, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <param name="keySelector">The key of a record, such as its id.</param>
    /// <param name="comparer">Compares the keys; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TRecord>> ToDictionaryAsync<TKey>(Func<TRecord, TKey> keySelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        return ToDictionaryAsync(keySelector, static item => item, comparer, cancellationToken);
    }

    /// <summary>Reads the records into a dictionary of a value of each by a key of each: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <typeparam name="TElement">The value.</typeparam>
    /// <param name="keySelector">The key of a record, such as its id.</param>
    /// <param name="elementSelector">The value of a record, such as its name.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The values by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TElement>> ToDictionaryAsync<TKey, TElement>(Func<TRecord, TKey> keySelector, Func<TRecord, TElement> elementSelector, CancellationToken cancellationToken = default)
        where TKey : notnull
        => ToDictionaryAsync(keySelector, elementSelector, null, cancellationToken);

    /// <summary>Reads the records into a dictionary of a value of each by a key of each, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <typeparam name="TElement">The value.</typeparam>
    /// <param name="keySelector">The key of a record, such as its id.</param>
    /// <param name="elementSelector">The value of a record, such as its name.</param>
    /// <param name="comparer">Compares the keys; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The values by their keys.</returns>
    /// <exception cref="ArgumentException">Two records have the same key.</exception>
    public Task<IReadOnlyDictionary<TKey, TElement>> ToDictionaryAsync<TKey, TElement>(Func<TRecord, TKey> keySelector, Func<TRecord, TElement> elementSelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        return ReadDictionaryAsync(keySelector, elementSelector, comparer, cancellationToken);
    }

    /// <summary>Reads the records into a set: one <c>.get</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records.</returns>
    public Task<IReadOnlySet<TRecord>> ToHashSetAsync(CancellationToken cancellationToken = default) => ToHashSetAsync(null, cancellationToken);

    /// <summary>Reads the records into a set, compared by <paramref name="comparer"/>: one <c>.get</c>.</summary>
    /// <param name="comparer">Compares the records; the default comparer when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records.</returns>
    public async Task<IReadOnlySet<TRecord>> ToHashSetAsync(IEqualityComparer<TRecord>? comparer, CancellationToken cancellationToken = default)
        => (await ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(comparer);

    private async Task<IReadOnlyDictionary<TKey, TElement>> ReadDictionaryAsync<TKey, TElement>(Func<TRecord, TKey> keySelector, Func<TRecord, TElement> elementSelector, IEqualityComparer<TKey>? comparer, CancellationToken cancellationToken)
        where TKey : notnull
        => (await ToListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(keySelector, elementSelector, comparer);

    /// <summary>Reads the first record that matches <paramref name="predicate"/> as well, with <c>limit: 1</c>: <c>Where(predicate).FirstAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record.</returns>
    /// <exception cref="InvalidOperationException">No record matches.</exception>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<TRecord> FirstAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).FirstAsync(cancellationToken);

    /// <summary>Reads the first record that matches <paramref name="predicate"/> as well, with <c>limit: 1</c>: <c>Where(predicate).FirstOrDefaultAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record; the default when none matches.</returns>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<TRecord?> FirstOrDefaultAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Reads the one record that matches <paramref name="predicate"/> as well, with <c>limit: 2</c>: <c>Where(predicate).SingleAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record.</returns>
    /// <exception cref="InvalidOperationException">No record, or more than one, matches.</exception>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<TRecord> SingleAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).SingleAsync(cancellationToken);

    /// <summary>Reads the one record that matches <paramref name="predicate"/> as well, with <c>limit: 2</c>: <c>Where(predicate).SingleOrDefaultAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The record; the default when none matches.</returns>
    /// <exception cref="InvalidOperationException">More than one record matches.</exception>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<TRecord?> SingleOrDefaultAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).SingleOrDefaultAsync(cancellationToken);

    /// <summary>How many records match <paramref name="predicate"/> as well: <c>Where(predicate).CountAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> records match: use <see cref="LongCountAsync(Func{TWhere, ZabbixCondition{TRecord}}, CancellationToken)"/>.</exception>
    public Task<int> CountAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).CountAsync(cancellationToken);

    /// <summary>How many records match <paramref name="predicate"/> as well, as a 64-bit integer: <c>Where(predicate).LongCountAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<long> LongCountAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).LongCountAsync(cancellationToken);

    /// <summary>Whether any record matches <paramref name="predicate"/> as well, with <c>limit: 1</c>: <c>Where(predicate).AnyAsync()</c>.</summary>
    /// <param name="predicate">The condition, as <see cref="Where"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether one does.</returns>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown before any call.</exception>
    public Task<bool> AnyAsync(Func<TWhere, ZabbixCondition<TRecord>> predicate, CancellationToken cancellationToken = default)
        => Where(predicate).AnyAsync(cancellationToken);

    /// <summary>Unsupported: Zabbix's get has no "last".</summary>
    /// <param name="cancellationToken">Unused.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.Last, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<TRecord> LastAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(ZabbixQueryMessages.Last);

    /// <inheritdoc cref="LastAsync(CancellationToken)"/>
    [Obsolete(ZabbixQueryMessages.Last, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<TRecord?> LastOrDefaultAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(ZabbixQueryMessages.Last);

    /// <summary>Unsupported: Zabbix's get doesn't group.</summary>
    /// <typeparam name="TKey">The key.</typeparam>
    /// <param name="keySelector">Unused.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.GroupBy, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> GroupBy<TKey>(Func<TRecord, TKey> keySelector) => throw new NotSupportedException(ZabbixQueryMessages.GroupBy);

    /// <summary>Unsupported: a get answers each record once.</summary>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.Distinct, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Distinct() => throw new NotSupportedException(ZabbixQueryMessages.Distinct);

    /// <summary>
    /// Reads the records for <c>await foreach</c>, which binds to this by its name: page by page through the client's
    /// <c>EnumerateAsync</c> where the get has one (ADR 0033), so a read of 5,000 or fewer is one <c>.get</c> and a larger
    /// one is read a page at a time; one <c>.get</c>, read whole, where it has none.
    /// </summary>
    /// <param name="cancellationToken">Stops the next request.</param>
    /// <returns>The records.</returns>
    public IAsyncEnumerator<TRecord> GetAsyncEnumerator(CancellationToken cancellationToken = default) => AsAsyncEnumerable(cancellationToken).GetAsyncEnumerator(cancellationToken);

    /// <summary>
    /// The explicit step to .NET's own LINQ: what follows runs over the records read, not on the server. The records are
    /// read on the first <c>MoveNextAsync</c>, page by page where the client pages the get, as <c>await foreach</c> reads them.
    /// </summary>
    /// <param name="cancellationToken">Stops the next request.</param>
    /// <returns>The records.</returns>
    public IAsyncEnumerable<TRecord> AsAsyncEnumerable(CancellationToken cancellationToken = default) => ReadAsync(cancellationToken);

    private IAsyncEnumerable<TRecord> ReadAsync(CancellationToken cancellationToken)
        => ToParameters() is { } parameters ? ((IZabbixProjectionSource<TRecord, TParameters>)this).EnumerateAsync(parameters, cancellationToken) : AsyncEnumerable.Empty<TRecord>();

    /// <summary>The query's condition, sort and limit, for a debugger.</summary>
    /// <returns>The parts.</returns>
    public override string ToString()
        => (_condition?.ToString() ?? "everything")
        + (_order.Count > 0 ? "\norder by " + string.Join(", ", _order) : string.Empty)
        + (_limit is { } limit ? "\ntake " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);

    /// <inheritdoc/>
    Task<IReadOnlyList<TRecord>> IZabbixProjectionSource<TRecord, TParameters>.GetAsync(TParameters parameters, CancellationToken cancellationToken) => _source.Get(parameters, cancellationToken);

    /// <inheritdoc/>
    IAsyncEnumerable<TRecord> IZabbixProjectionSource<TRecord, TParameters>.EnumerateAsync(TParameters parameters, CancellationToken cancellationToken)
        => _source.Enumerate?.Invoke(parameters, cancellationToken) ?? ReadWholeAsync(parameters, cancellationToken);

    // one .get, read whole: a get the client doesn't page, or a cursor get whose sort the query set
    private async IAsyncEnumerable<TRecord> ReadWholeAsync(TParameters parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (TRecord record in await _source.Get(parameters, cancellationToken).ConfigureAwait(false)) yield return record;
    }

    TParameters? IZabbixProjectionSource<TRecord, TParameters>.ToParameters(IReadOnlyList<string>? output, int? limit) => ToParameters(output, limit);

    Task<long> IZabbixProjectionSource<TRecord, TParameters>.LongCountAsync(int? limit, CancellationToken cancellationToken)
        => (limit is { } most ? Take(most) : this).LongCountAsync(cancellationToken);

    private TParameters? ToParameters(IReadOnlyList<string>? output, int? limit)
    {
        ZabbixLoweredQuery? lowered = _condition is null ? ZabbixLoweredQuery.None : ZabbixLoweredQuery.Lower(_condition);
        if (lowered is null) return null;
        TParameters parameters = _source.Create();
        int? taken = (_limit, limit) switch
        {
            ({ } a, { } b) => Math.Min(a, b),
            (var a, var b) => a ?? b,
        };
        _source.Apply(parameters, lowered, _order, taken, output is null ? null : [.. output.Select(static wire => new ZabbixField<TRecord>(wire))]);
        foreach (Action<TParameters> configure in _configure) configure(parameters);
        return parameters;
    }

    // the query with a select option for the property; refused now, so the exception points at the call that asked
    private ZabbixQuery<TRecord, TWhere, TSort, TParameters> Including(string property)
    {
        if (!_source.Include(_source.Create(), property))
            throw new NotSupportedException($"{typeof(TRecord).Name}.{property} isn't a field the get's output or a select option returns.");
        Func<TParameters, string, bool> include = _source.Include;
        return new(_source, _condition, _order, _limit, [.. _configure, parameters => include(parameters, property)], _batch);
    }

    private ZabbixQuery<TRecord, TWhere, TSort, TParameters> Order(Func<TSort, ZabbixField<TRecord>> field, ListSortDirection direction, bool then)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (then && _order.Count == 0) throw new InvalidOperationException("ThenBy follows an OrderBy.");
        var next = new ZabbixSort<TRecord>(field(_source.Sort), direction);
        return new(_source, _condition, then ? [.. _order, next] : [next], _limit, _configure, _batch);
    }

    private sealed class FieldReads(ParameterExpression record) : ExpressionVisitor
    {
        public SortedSet<string> Read { get; } = new(StringComparer.Ordinal);

        public bool Whole { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression == record)
            {
                Read.Add(node.Member.Name);
                return node;
            }
            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            // the record itself escapes the selector: read every field
            if (node == record) Whole = true;
            return node;
        }
    }
}

/// <summary>What a projection needs of the query it shapes: its parameters, and the client's read.</summary>
internal interface IZabbixProjectionSource<TRecord, TParameters>
{
    TParameters? ToParameters(IReadOnlyList<string>? output, int? limit);

    Task<IReadOnlyList<TRecord>> GetAsync(TParameters parameters, CancellationToken cancellationToken);

    /// <summary>The records the parameters select, page by page where the client pages the get, else one <c>.get</c>.</summary>
    IAsyncEnumerable<TRecord> EnumerateAsync(TParameters parameters, CancellationToken cancellationToken);

    /// <summary>How many records the query returns, held to <paramref name="limit"/> as well as its own.</summary>
    Task<long> LongCountAsync(int? limit, CancellationToken cancellationToken);
}

/// <summary>
/// What a generated client hands its queries: the get's views and the client's own reads, and how the get's record takes
/// the parameters a query sets.
/// </summary>
internal sealed record ZabbixQuerySource<TRecord, TWhere, TSort, TParameters>(
    Func<TParameters> Create,
    TWhere Where,
    TSort Sort,
    Action<TParameters, ZabbixLoweredQuery, IReadOnlyList<ZabbixSort<TRecord>>, int?, IReadOnlyList<ZabbixField<TRecord>>?> Apply,
    Func<string, string?> WireOf,
    Func<TParameters, string, bool> Include,
    Func<TParameters, CancellationToken, Task<IReadOnlyList<TRecord>>> Get,
    Func<TParameters, CancellationToken, Task<long>>? Count,
    object Client,
    Func<TParameters, CancellationToken, IAsyncEnumerable<TRecord>?>? Enumerate = null)
    where TParameters : class;

/// <summary>A record's id, as a query's action reads it: the reply always carries it, so a missing one is a broken reply.</summary>
internal static class ZabbixQueryIds
{
    public static ulong Of(ulong id) => id;

    public static ulong Of(ulong? id) => id ?? throw new InvalidDataException("A record the query read has no id, which every reply of the get carries.");

    public static TId Of<TId>(TId id) where TId : struct, IZabbixId<TId> => id;

    public static TId Of<TId>(TId? id) where TId : struct, IZabbixId<TId> => id ?? throw new InvalidDataException("A record the query read has no id, which every reply of the get carries.");
}

