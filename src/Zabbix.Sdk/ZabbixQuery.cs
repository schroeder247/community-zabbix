// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Community.Zabbix;

/// <summary>
/// Represents a typed <c>.get</c> over <typeparamref name="TRecord"/>, built with LINQ's method names and sent as one
/// request (ADR 0032). Each method returns a new query; nothing is sent until a terminal method (<see cref="ToListAsync"/>,
/// <see cref="CountAsync"/>, <c>await foreach</c>) runs.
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
/// <typeparamref name="TParameters"/> and runs through the client's <c>GetAsync</c>, so retry, telemetry and tests see an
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
/// foreach (var host in await web.Take(10).ToListAsync()) Console.WriteLine(host.VisibleName);
/// </code>
/// </example>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Not a collection: the query's name is what it is.")]
public sealed class ZabbixQuery<TRecord, TWhere, TSort, TParameters> : IZabbixProjectionSource<TRecord, TParameters>
    where TParameters : class, IZabbixGetParameters<TRecord>
{
    private readonly ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> _source;
    private readonly ZabbixConditionState? _condition;
    private readonly IReadOnlyList<ZabbixSort<TRecord>> _order;
    private readonly int? _limit;
    private readonly IReadOnlyList<Action<TParameters>> _configure;

    internal ZabbixQuery(ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> source)
        : this(source, null, [], null, [])
    {
    }

    private ZabbixQuery(ZabbixQuerySource<TRecord, TWhere, TSort, TParameters> source, ZabbixConditionState? condition,
        IReadOnlyList<ZabbixSort<TRecord>> order, int? limit, IReadOnlyList<Action<TParameters>> configure)
        => (_source, _condition, _order, _limit, _configure) = (source, condition, order, limit, configure);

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
        return new(_source, condition, _order, _limit, _configure);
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
        return new(_source, _condition, _order, _limit is { } limit ? Math.Min(limit, count) : count, _configure);
    }

    /// <summary>Unsupported: Zabbix's get has no offset.</summary>
    /// <param name="count">The records to skip.</param>
    /// <returns>Never returns.</returns>
    [Obsolete("Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ZabbixQuery<TRecord, TWhere, TSort, TParameters> Skip(int count) => throw new NotSupportedException();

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
        return new(_source, _condition, _order, _limit, [.. _configure, configure]);
    }

    /// <summary>
    /// Reads only the fields <paramref name="selector"/> uses (<c>output</c>), and shapes each record in .NET. The body may
    /// call anything: only its reads of the record's properties are sent. A body that uses the whole record sends
    /// <c>extend</c>.
    /// </summary>
    /// <typeparam name="TResult">What each record becomes.</typeparam>
    /// <param name="selector">Shapes a record.</param>
    /// <returns>The projected query.</returns>
    /// <exception cref="NotSupportedException">The body reads a property that <c>output</c> doesn't return (one a
    /// <c>select</c> option fills): set the option with <see cref="Configure"/>, and select the whole record.</exception>
    public ZabbixProjection<TRecord, TParameters, TResult> Select<TResult>(Expression<Func<TRecord, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        IReadOnlyList<string>? output = OutputOf(selector);
        return new(this, output, selector.Compile(preferInterpretation: !RuntimeFeature.IsDynamicCodeCompiled), null);
    }

    /// <summary>The parameters this query sends, for a test or a log.</summary>
    /// <returns>The parameters; <see langword="null"/> when no record can match, and no call will be made.</returns>
    public TParameters? ToParameters() => ToParameters(null, null);

    /// <summary>Reads the records: one <c>.get</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records, in the order the server answered them; empty when none matches.</returns>
    public async Task<List<TRecord>> ToListAsync(CancellationToken cancellationToken = default)
        => ToParameters() is { } parameters ? [.. await _source.Get(parameters, cancellationToken).ConfigureAwait(false)] : [];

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

    /// <summary>How many records match: <c>countOutput</c>, which Zabbix counts without sending them.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The count; 0 without a call when no record can match.</returns>
    /// <exception cref="NotSupportedException">The get can't count.</exception>
    public async Task<long> CountAsync(CancellationToken cancellationToken = default)
    {
        Func<TParameters, CancellationToken, Task<long>> count = _source.Count ?? throw new NotSupportedException("This get can't count (it has no countOutput).");
        if (ToParameters() is not { } parameters) return 0;
        parameters.Limit = null;
        return await count(parameters, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether any record matches, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether one does.</returns>
    public async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
        => (await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>Reads the records for <c>await foreach</c>, which binds to this by its name: one <c>.get</c>, read whole.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records.</returns>
    public IAsyncEnumerator<TRecord> GetAsyncEnumerator(CancellationToken cancellationToken = default) => AsAsyncEnumerable(cancellationToken).GetAsyncEnumerator(cancellationToken);

    /// <summary>
    /// The explicit step to .NET's own LINQ: what follows runs over the records read, not on the server. The records are
    /// read with one <c>.get</c> on the first <c>MoveNextAsync</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The records.</returns>
    public IAsyncEnumerable<TRecord> AsAsyncEnumerable(CancellationToken cancellationToken = default) => ReadAsync(cancellationToken);

    private async IAsyncEnumerable<TRecord> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (TRecord record in await ToListAsync(cancellationToken).ConfigureAwait(false)) yield return record;
    }

    /// <summary>The query's condition, sort and limit, for a debugger.</summary>
    /// <returns>The parts.</returns>
    public override string ToString()
        => (_condition?.ToString() ?? "everything")
        + (_order.Count > 0 ? "\norder by " + string.Join(", ", _order) : string.Empty)
        + (_limit is { } limit ? "\ntake " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);

    /// <inheritdoc/>
    Task<IReadOnlyList<TRecord>> IZabbixProjectionSource<TRecord, TParameters>.GetAsync(TParameters parameters, CancellationToken cancellationToken) => _source.Get(parameters, cancellationToken);

    TParameters? IZabbixProjectionSource<TRecord, TParameters>.ToParameters(IReadOnlyList<string>? output, int? limit) => ToParameters(output, limit);

    private TParameters? ToParameters(IReadOnlyList<string>? output, int? limit)
    {
        ZabbixLoweredQuery? lowered = _condition is null ? ZabbixLoweredQuery.None : ZabbixLoweredQuery.Lower(_condition);
        if (lowered is null) return null;
        TParameters parameters = _source.Create();
        foreach ((string field, ZabbixFieldValue value) in lowered.Filter) parameters.Filter[field] = value;
        foreach ((string field, ZabbixFieldValue value) in lowered.Search) parameters.Search[field] = value;
        parameters.SearchByAny = lowered.SearchByAny;
        parameters.StartSearch = lowered.StartSearch;
        parameters.ExcludeSearch = lowered.ExcludeSearch;
        parameters.SearchWildcardsEnabled = lowered.SearchWildcardsEnabled;
        _source.Apply(parameters, lowered.Parameters);
        if (_order.Count > 0) parameters.Sort = _order;
        parameters.Limit = (_limit, limit) switch
        {
            ({ } a, { } b) => Math.Min(a, b),
            (var a, var b) => a ?? b,
        };
        if (output is not null) parameters.Output = ZabbixOutput.Of<TRecord>([.. output.Select(static wire => new ZabbixField<TRecord>(wire))]);
        foreach (Action<TParameters> configure in _configure) configure(parameters);
        return parameters;
    }

    private ZabbixQuery<TRecord, TWhere, TSort, TParameters> Order(Func<TSort, ZabbixField<TRecord>> field, ListSortDirection direction, bool then)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (then && _order.Count == 0) throw new InvalidOperationException("ThenBy follows an OrderBy.");
        var next = new ZabbixSort<TRecord>(field(_source.Sort), direction);
        return new(_source, _condition, then ? [.. _order, next] : [next], _limit, _configure);
    }

    // the record's properties the selector reads, as wire names; null (extend) when it uses the record as a whole
    private List<string>? OutputOf<TResult>(Expression<Func<TRecord, TResult>> selector)
    {
        var reads = new FieldReads(selector.Parameters[0]);
        reads.Visit(selector.Body);
        if (reads.Whole) return null;
        var wires = new List<string>();
        foreach (string property in reads.Read)
        {
            wires.Add(_source.WireOf(property)
                ?? throw new NotSupportedException($"{typeof(TRecord).Name}.{property} isn't a field the get's output returns: a select option fills it. Set the option with Configure(q => ...), and select the whole record."));
        }
        return wires;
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

/// <summary>
/// Represents a typed query whose records are shaped in .NET after the call (<see cref="ZabbixQuery{TRecord, TWhere, TSort, TParameters}.Select"/>).
/// Only <see cref="Take"/> and the terminal methods follow, so a <c>where</c> after <c>select</c> doesn't compile.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TParameters">The get's parameters.</typeparam>
/// <typeparam name="TResult">What each record becomes.</typeparam>
public sealed class ZabbixProjection<TRecord, TParameters, TResult>
    where TParameters : class, IZabbixGetParameters<TRecord>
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
    public async Task<List<TResult>> ToListAsync(CancellationToken cancellationToken = default)
        => ToParameters() is { } parameters ? [.. (await _query.GetAsync(parameters, cancellationToken).ConfigureAwait(false)).Select(_shape)] : [];

    /// <summary>Reads and shapes the first record, with <c>limit: 1</c>.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped record; the default when none matches.</returns>
    public async Task<TResult?> FirstOrDefaultAsync(CancellationToken cancellationToken = default)
        => await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false) is [TResult first, ..] ? first : default;

    /// <summary>Reads the shaped records for <c>await foreach</c>: one <c>.get</c>, read whole.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records.</returns>
    public IAsyncEnumerator<TResult> GetAsyncEnumerator(CancellationToken cancellationToken = default) => AsAsyncEnumerable(cancellationToken).GetAsyncEnumerator(cancellationToken);

    /// <summary>The explicit step to .NET's own LINQ over the shaped records read.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The shaped records.</returns>
    public IAsyncEnumerable<TResult> AsAsyncEnumerable(CancellationToken cancellationToken = default) => ReadAsync(cancellationToken);

    private async IAsyncEnumerable<TResult> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (TResult result in await ToListAsync(cancellationToken).ConfigureAwait(false)) yield return result;
    }
}

/// <summary>What a projection needs of the query it shapes: its parameters, and the client's read.</summary>
internal interface IZabbixProjectionSource<TRecord, TParameters>
{
    TParameters? ToParameters(IReadOnlyList<string>? output, int? limit);

    Task<IReadOnlyList<TRecord>> GetAsync(TParameters parameters, CancellationToken cancellationToken);
}

/// <summary>
/// What a generated client hands its queries: the get's views and the client's own reads, and how the get's record takes
/// the parameters a query sets.
/// </summary>
internal sealed record ZabbixQuerySource<TRecord, TWhere, TSort, TParameters>(
    Func<TParameters> Create,
    TWhere Where,
    TSort Sort,
    Action<TParameters, ZabbixQueryParameters> Apply,
    Func<string, string?> WireOf,
    Func<TParameters, CancellationToken, Task<IReadOnlyList<TRecord>>> Get,
    Func<TParameters, CancellationToken, Task<long>>? Count)
    where TParameters : class, IZabbixGetParameters<TRecord>;
