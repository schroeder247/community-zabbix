// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
//
// Hand-written part of the sketch (would live in Zabbix.Sdk): the query. It has LINQ's method names, so C#'s query
// syntax binds to it, but it is not IQueryable, IEnumerable or IAsyncEnumerable: an operator it lacks doesn't fall
// back to LINQ to Objects, it fails to compile. AsAsyncEnumerable() is the explicit step to .NET-side LINQ.
using System.ComponentModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Community.Zabbix.Prototype;

/// <summary>Stand-in for a generated <c>*GetParameters</c> record: the request a query lowers to.</summary>
public sealed record ZabbixGetRequest
{
    [JsonPropertyName("output")] public object? Output { get; init; }
    [JsonPropertyName("filter")] public Dictionary<string, object[]>? Filter { get; init; }
    [JsonPropertyName("search")] public Dictionary<string, string[]>? Search { get; init; }
    [JsonPropertyName("searchByAny")] public bool? SearchByAny { get; init; }
    [JsonPropertyName("startSearch")] public bool? StartSearch { get; init; }
    [JsonPropertyName("excludeSearch")] public bool? ExcludeSearch { get; init; }
    [JsonPropertyName("searchWildcardsEnabled")] public bool? SearchWildcardsEnabled { get; init; }
    [JsonPropertyName("sortfield")] public string[]? SortField { get; init; }
    [JsonPropertyName("sortorder")] public string[]? SortOrder { get; init; }
    [JsonPropertyName("limit")] public int? Limit { get; init; }
    [JsonPropertyName("countOutput")] public bool? CountOutput { get; init; }
    /// <summary>The get's own parameters: ranges, id lists, flags, tags (the generated record has a property for each).</summary>
    [JsonExtensionData] public Dictionary<string, object>? Parameters { get; init; }
}

/// <summary>What a generated record says about itself: the wire name of each property, for <c>Select</c>'s <c>output</c>.</summary>
public interface IZabbixRecord
{
    static abstract IReadOnlyDictionary<string, string> WireNames { get; }
}

/// <summary>Runs a request: the generated client's <c>GetAsync</c> in the SDK.</summary>
public interface IZabbixGetExecutor<TRecord>
{
    Task<IReadOnlyList<TRecord>> GetAsync(ZabbixGetRequest request, CancellationToken cancellationToken);
    Task<long> CountAsync(ZabbixGetRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// A typed <c>.get</c> over <typeparamref name="TRecord"/>, built with LINQ's names and sent as one request. Immutable:
/// each method returns a new query. <typeparamref name="TWhere"/> holds the fields the get can filter and search,
/// <typeparamref name="TSort"/> those it can sort by, so a lambda only sees what Zabbix can do with it.
/// </summary>
public sealed class ZabbixQuery<TRecord, TWhere, TSort> where TRecord : IZabbixRecord
{
    private readonly IZabbixGetExecutor<TRecord> _executor;
    private readonly TWhere _where;
    private readonly TSort _sort;
    private readonly ZabbixCondition<TRecord>? _condition;
    private readonly IReadOnlyList<(ZabbixSortField<TRecord> Field, bool Descending)> _order;
    private readonly int? _limit;

    internal ZabbixQuery(IZabbixGetExecutor<TRecord> executor, TWhere where, TSort sort)
        : this(executor, where, sort, null, [], null) { }

    private ZabbixQuery(IZabbixGetExecutor<TRecord> executor, TWhere where, TSort sort, ZabbixCondition<TRecord>? condition,
        IReadOnlyList<(ZabbixSortField<TRecord>, bool)> order, int? limit)
        => (_executor, _where, _sort, _condition, _order, _limit) = (executor, where, sort, condition, order, limit);

    /// <summary>Keeps the records <paramref name="predicate"/> states. A second Where ANDs with the first.</summary>
    /// <exception cref="ArgumentException">The condition mixes AND and OR in a way one get can't send; thrown here, before any call.</exception>
    public ZabbixQuery<TRecord, TWhere, TSort> Where(Func<TWhere, ZabbixCondition<TRecord>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ZabbixCondition<TRecord> next = predicate(_where);
        ZabbixCondition<TRecord> condition = _condition is null ? next : Conditions.And(_condition, next);
        _ = Lowering.Lower(condition); // validate now, so the stack trace points at the Where
        return new(_executor, _where, _sort, condition, _order, _limit);
    }

    /// <summary>Sorts by a field, lowest first: <c>sortfield</c>, <c>sortorder</c>. Replaces any earlier order.</summary>
    public ZabbixQuery<TRecord, TWhere, TSort> OrderBy(Func<TSort, ZabbixSortField<TRecord>> field) => Order(field, false, then: false);
    /// <summary>Sorts by a field, highest first.</summary>
    public ZabbixQuery<TRecord, TWhere, TSort> OrderByDescending(Func<TSort, ZabbixSortField<TRecord>> field) => Order(field, true, then: false);
    /// <summary>Sorts ties by another field, lowest first.</summary>
    public ZabbixQuery<TRecord, TWhere, TSort> ThenBy(Func<TSort, ZabbixSortField<TRecord>> field) => Order(field, false, then: true);
    /// <summary>Sorts ties by another field, highest first.</summary>
    public ZabbixQuery<TRecord, TWhere, TSort> ThenByDescending(Func<TSort, ZabbixSortField<TRecord>> field) => Order(field, true, then: true);

    /// <summary>At most <paramref name="count"/> records: <c>limit</c>.</summary>
    public ZabbixQuery<TRecord, TWhere, TSort> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(_executor, _where, _sort, _condition, _order, _limit is { } l ? Math.Min(l, count) : count);
    }

    [Obsolete("Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ZabbixQuery<TRecord, TWhere, TSort> Skip(int count) => throw new NotSupportedException();

    /// <summary>
    /// Reads only the fields <paramref name="selector"/> uses (<c>output</c>) and shapes each record in .NET. The body
    /// may call anything: only its reads of the record's properties are sent. A use of the whole record sends <c>extend</c>.
    /// </summary>
    public ZabbixProjection<TRecord, TResult> Select<TResult>(Expression<Func<TRecord, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        string[]? output = OutputOf(selector);
        return new(_executor, () => ToRequest(output), selector.Compile());
    }

    /// <summary>The request this query sends, for a test or a log; null when no record can match and nothing is sent.</summary>
    public ZabbixGetRequest? ToRequest() => ToRequest(output: null);

    public async Task<List<TRecord>> ToListAsync(CancellationToken cancellationToken = default)
        => ToRequest() is { } request ? [.. await _executor.GetAsync(request, cancellationToken).ConfigureAwait(false)] : [];

    public async Task<TRecord?> FirstOrDefaultAsync(CancellationToken cancellationToken = default)
        => (await Take(1).ToListAsync(cancellationToken).ConfigureAwait(false)) is [var first, ..] ? first : default;

    /// <summary>How many records match: <c>countOutput</c>, which Zabbix counts without sending them.</summary>
    public async Task<long> CountAsync(CancellationToken cancellationToken = default)
        => ToRequest() is { } request ? await _executor.CountAsync(request with { CountOutput = true, Limit = null }, cancellationToken).ConfigureAwait(false) : 0;

    /// <summary><c>await foreach</c> by the pattern, without implementing <see cref="IAsyncEnumerable{T}"/>.</summary>
    public async IAsyncEnumerator<TRecord> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        foreach (TRecord record in await ToListAsync(cancellationToken).ConfigureAwait(false)) yield return record;
    }

    /// <summary>The explicit step to .NET's own LINQ: what follows runs on the records read, not on the server.</summary>
    public async IAsyncEnumerable<TRecord> AsAsyncEnumerable([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (TRecord record in await ToListAsync(cancellationToken).ConfigureAwait(false)) yield return record;
    }

    internal ZabbixGetRequest? ToRequest(string[]? output)
    {
        Lowered? lowered = _condition is null ? new Lowered(null, null, null, null, null, null) : Lowering.Lower(_condition);
        if (lowered is null) return null;
        return new ZabbixGetRequest
        {
            Output = output is null ? "extend" : output,
            Filter = lowered.Filter,
            Search = lowered.Search,
            SearchByAny = lowered.SearchByAny,
            StartSearch = lowered.StartSearch,
            ExcludeSearch = lowered.ExcludeSearch,
            SearchWildcardsEnabled = lowered.Wildcards,
            SortField = _order.Count == 0 ? null : [.. _order.Select(o => o.Field.WireName)],
            SortOrder = _order.Count == 0 ? null : [.. _order.Select(o => o.Descending ? "DESC" : "ASC")],
            Limit = _limit,
            Parameters = lowered.Parameters,
        };
    }

    private ZabbixQuery<TRecord, TWhere, TSort> Order(Func<TSort, ZabbixSortField<TRecord>> field, bool descending, bool then)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (then && _order.Count == 0) throw new InvalidOperationException("ThenBy follows an OrderBy.");
        (ZabbixSortField<TRecord>, bool) next = (field(_sort), descending);
        return new(_executor, _where, _sort, _condition, then ? [.. _order, next] : [next], _limit);
    }

    // the record's properties the selector reads; null (extend) when it uses the record as a whole
    private static string[]? OutputOf<TResult>(Expression<Func<TRecord, TResult>> selector)
    {
        var visitor = new FieldReads(selector.Parameters[0]);
        visitor.Visit(selector.Body);
        return visitor.Whole ? null : [.. visitor.Read.Select(p => TRecord.WireNames.TryGetValue(p, out string? wire) ? wire : throw new NotSupportedException($"{typeof(TRecord).Name}.{p} isn't a field Zabbix returns."))];
    }

    private sealed class FieldReads(ParameterExpression record) : ExpressionVisitor
    {
        public SortedSet<string> Read { get; } = new(StringComparer.Ordinal);
        public bool Whole { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression == record) { Read.Add(node.Member.Name); return node; }
            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == record) Whole = true; // the record itself escapes: read every field
            return node;
        }
    }
}

/// <summary>A query whose records are shaped in .NET after the call. Only Take and the terminal methods follow.</summary>
public sealed class ZabbixProjection<TRecord, TResult> where TRecord : IZabbixRecord
{
    private readonly IZabbixGetExecutor<TRecord> _executor;
    private readonly Func<ZabbixGetRequest?> _request;
    private readonly Func<TRecord, TResult> _shape;

    internal ZabbixProjection(IZabbixGetExecutor<TRecord> executor, Func<ZabbixGetRequest?> request, Func<TRecord, TResult> shape)
        => (_executor, _request, _shape) = (executor, request, shape);

    /// <summary>At most <paramref name="count"/> records: <c>limit</c>.</summary>
    public ZabbixProjection<TRecord, TResult> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(_executor, () => _request() is { } r ? r with { Limit = Math.Min(r.Limit ?? count, count) } : null, _shape);
    }

    /// <summary>The request this query sends; null when no record can match and nothing is sent.</summary>
    public ZabbixGetRequest? ToRequest() => _request();

    public async Task<List<TResult>> ToListAsync(CancellationToken cancellationToken = default)
        => ToRequest() is { } request ? [.. (await _executor.GetAsync(request, cancellationToken).ConfigureAwait(false)).Select(_shape)] : [];
}

internal sealed record Lowered(Dictionary<string, object[]>? Filter, Dictionary<string, string[]>? Search,
    bool? SearchByAny, bool? StartSearch, bool? ExcludeSearch, bool? Wildcards, Dictionary<string, object>? Parameters = null);

/// <summary>A condition as one get's grammar: the checks that need the whole condition, then the flags.</summary>
internal static class Lowering
{
    /// <returns>The parameters; null when no record can match.</returns>
    public static Lowered? Lower<T>(ZabbixCondition<T> c)
    {
        if (c.Unsatisfiable || c.Params.Empty) return null;

        // searchByAny is one flag for both groups: each group of two or more must want the same glue
        bool filterAny = c.Filter.Count > 1 && c.FilterGlue == Glue.Any;
        bool filterAll = c.Filter.Count > 1 && c.FilterGlue != Glue.Any;
        bool searchAny = c.Search.Count > 1 && c.SearchGlue == Glue.Any;
        bool searchAll = c.Search.Count > 1 && c.SearchGlue != Glue.Any;
        if ((filterAny && searchAll) || (filterAll && searchAny))
            throw new ArgumentException("Zabbix ORs both the filter and the search, or neither (searchByAny): '(a == 1 || b == 2) && x.Contains(\"p\") && y.Contains(\"q\")' can't be sent.");

        // one search mode per get: plain contains, startSearch, or wildcards, which can state the other two
        SearchKind[] kinds = [.. c.Search.Select(s => s.Kind).Distinct()];
        bool wildcards = kinds.Length > 1 || kinds is [SearchKind.Like];
        Dictionary<string, string[]>? search = c.Search.Count == 0 ? null : c.Search
            .GroupBy(s => s.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(s => Pattern(s.Kind, s.Text, wildcards)).ToArray(), StringComparer.Ordinal);

        return new(
            c.Filter.Count == 0 ? null : c.Filter.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal),
            search,
            filterAny || searchAny ? true : null,
            !wildcards && kinds is [SearchKind.StartsWith] ? true : null,
            c.Excluded && c.Search.Count > 0 ? true : null,
            wildcards ? true : null,
            Parameters(c));
    }

    private static Dictionary<string, object>? Parameters<T>(ZabbixCondition<T> c)
    {
        var all = new Dictionary<string, object>(c.Params.Lower(), StringComparer.Ordinal);
        foreach (TagGroup g in c.Tags.Values)
        {
            all[g.Wire] = g.Items.Select(i => new Dictionary<string, object> { ["tag"] = i.Tag, ["value"] = i.Value, ["operator"] = i.Op }).ToArray();
            all[g.EvalType] = g.Glue == Glue.Any ? 2 : 0;
        }
        return all.Count == 0 ? null : all;
    }

    private static string Pattern(SearchKind kind, string text, bool wildcards)
    {
        if (!wildcards || kind == SearchKind.Like) return text;
        if (text.Contains('*'))
            throw new ArgumentException($"'{text}' holds '*', which this search must send as a wildcard (it mixes Contains, StartsWith and Like), and Zabbix has no escape for it.");
        return kind == SearchKind.Contains ? $"*{text}*" : $"{text}*";
    }
}

/// <summary>
/// The query methods a generated client carries: each starts a query. (C# 14 extension members could add these to the
/// clients from one hand-written file instead; ADR 0032, open question 5.)
/// </summary>
public abstract class ZabbixQueryRoot<TRecord, TWhere, TSort>(IZabbixGetExecutor<TRecord> executor, TWhere where, TSort sort)
    where TRecord : IZabbixRecord
{
    private ZabbixQuery<TRecord, TWhere, TSort> Query() => new(executor, where, sort);

    public ZabbixQuery<TRecord, TWhere, TSort> Where(Func<TWhere, ZabbixCondition<TRecord>> predicate) => Query().Where(predicate);
    public ZabbixQuery<TRecord, TWhere, TSort> OrderBy(Func<TSort, ZabbixSortField<TRecord>> field) => Query().OrderBy(field);
    public ZabbixQuery<TRecord, TWhere, TSort> OrderByDescending(Func<TSort, ZabbixSortField<TRecord>> field) => Query().OrderByDescending(field);
    public ZabbixQuery<TRecord, TWhere, TSort> Take(int count) => Query().Take(count);
    public ZabbixProjection<TRecord, TResult> Select<TResult>(Expression<Func<TRecord, TResult>> selector) => Query().Select(selector);
}
