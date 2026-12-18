// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
//
// Hand-written part of the sketch (would live in Zabbix.Abstractions): the condition a Where lambda returns, and the
// fields that build one. The operators exist only where Zabbix's get grammar has a meaning for them; the rest are
// declared [Obsolete(error: true)] so the compiler explains, rather than saying only "operator not defined".
using System.ComponentModel;

namespace Community.Zabbix.Prototype;

/// <summary>How a group of conditions joins: by one AND or one OR (<c>searchByAny</c>), and never both.</summary>
internal enum Glue { None, All, Any }

/// <summary>
/// A condition on <typeparamref name="TRecord"/> that a get's <c>filter</c> and <c>search</c> can state. The result of
/// <c>&amp;&amp;</c>. Two conditions AND together; only two filters, or two searches, OR together
/// (<see cref="ZabbixFilter{TRecord}"/>, <see cref="ZabbixSearch{TRecord}"/>).
/// </summary>
public class ZabbixCondition<TRecord>
{
    // filter: field -> values (IN); search: field -> patterns
    internal Dictionary<string, HashSet<object>> Filter { get; init; } = new(StringComparer.Ordinal);
    internal Glue FilterGlue { get; init; }
    internal List<(string Field, SearchKind Kind, string Text)> Search { get; init; } = [];
    internal Glue SearchGlue { get; init; }
    internal bool Excluded { get; init; }
    /// <summary>An IN over no values, or an AND of two that share none: no record matches, and no call is made.</summary>
    internal bool Unsatisfiable { get; init; }
    /// <summary>The get's own parameters besides filter and search (Parameters.cs).</summary>
    internal ParamBag Params { get; init; } = new();
    /// <summary>Tag filters by parameter (<c>tags</c>, <c>problem_tags</c>).</summary>
    internal Dictionary<string, TagGroup> Tags { get; init; } = new(StringComparer.Ordinal);

    internal ZabbixCondition() { }

    /// <summary>Both conditions hold: <c>filter</c> fields and <c>search</c> patterns AND together.</summary>
    public static ZabbixCondition<TRecord> operator &(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right)
        => Conditions.And(left, right);

    /// <summary>Unsupported: Zabbix ANDs the parts of a get with each other; only a part ORs within itself.</summary>
    [Obsolete("Zabbix ANDs the parts of a get (filter, search, tags, ranges, lists, flags): '||' joins two filters (==, In), two searches (Contains, StartsWith, Like) or two tag conditions, never two different parts, and never a group built with '&&'.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator |(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right)
        => throw new NotSupportedException();

    // && and || need these; a condition is never short-circuited, both sides are always built.
    /// <summary>Never true: the right side of <c>||</c> is always built.</summary>
    public static bool operator true(ZabbixCondition<TRecord> condition) => false;
    /// <summary>Never false: the right side of <c>&amp;&amp;</c> is always built.</summary>
    public static bool operator false(ZabbixCondition<TRecord> condition) => false;
}

/// <summary>Conditions on a get's <c>filter</c> alone: equal to a value, or one of several. They OR with each other.</summary>
public sealed class ZabbixFilter<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixFilter() { }

    /// <summary>Either filter holds: one field's values merge into one IN, different fields send <c>searchByAny</c>.</summary>
    public static ZabbixFilter<TRecord> operator |(ZabbixFilter<TRecord> left, ZabbixFilter<TRecord> right) => Conditions.OrFilters(left, right);

    /// <summary>Unsupported: Zabbix's filter has no negation.</summary>
    [Obsolete("Zabbix's filter has no 'not': list the values you want with In(...), or search with !field.Contains(...).", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !(ZabbixFilter<TRecord> condition) => throw new NotSupportedException();

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixFilter<TRecord> condition) => false;
    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixFilter<TRecord> condition) => false;
}

/// <summary>Conditions on a get's <c>search</c> alone: text a field contains, starts with or matches. They OR and negate.</summary>
public sealed class ZabbixSearch<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixSearch() { }

    /// <summary>Either search holds: <c>searchByAny</c>.</summary>
    public static ZabbixSearch<TRecord> operator |(ZabbixSearch<TRecord> left, ZabbixSearch<TRecord> right) => Conditions.OrSearches(left, right);

    /// <summary>The field doesn't match: <c>excludeSearch</c>, which Zabbix applies to every pattern of the get.</summary>
    public static ZabbixSearch<TRecord> operator !(ZabbixSearch<TRecord> condition) => Conditions.Not(condition);

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixSearch<TRecord> condition) => false;
    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixSearch<TRecord> condition) => false;
}

internal enum SearchKind { Contains, StartsWith, Like }

/// <summary>
/// A field a get can filter by: equal to a value, or <see cref="In(TValue[])"/> a list. Nothing else compiles, because
/// Zabbix's filter is IN and nothing else (<c>CApiService::dbFilter</c>).
/// </summary>
#pragma warning disable CS0660, CS0661 // == builds a condition; the field is never compared
public class ZabbixFilterField<TRecord, TValue> where TValue : notnull
{
    internal ZabbixFilterField(string wireName) => WireName = wireName;

    internal string WireName { get; }

    /// <summary>The field holds <paramref name="value"/>: <c>filter: { field: [value] }</c>.</summary>
    public static ZabbixFilter<TRecord> operator ==(ZabbixFilterField<TRecord, TValue> field, TValue value) => Conditions.In<TRecord, TValue>(field.WireName, [value]);

    /// <summary>The field holds one of <paramref name="values"/>: <c>filter: { field: [values] }</c>. None matches nothing, without a call.</summary>
    public ZabbixFilter<TRecord> In(params TValue[] values) => Conditions.In<TRecord, TValue>(WireName, values);

    /// <inheritdoc cref="In(TValue[])"/>
    public ZabbixFilter<TRecord> In(IEnumerable<TValue> values) => Conditions.In<TRecord, TValue>(WireName, [.. values]);

    [Obsolete("Zabbix's filter has no 'not equal': list the values you want with In(...).", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException();

    [Obsolete("Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException();

    [Obsolete("Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException();

    [Obsolete("Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException();

    [Obsolete("Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException();
}

/// <summary>A text field a get can both filter by (exact, <c>==</c>) and search (<see cref="Contains"/> and its kin).</summary>
public sealed class ZabbixTextField<TRecord> : ZabbixFilterField<TRecord, string>
{
    internal ZabbixTextField(string wireName) : base(wireName) { }

    /// <summary>The field contains <paramref name="text"/>, ignoring case as Zabbix does (it compares upper case).</summary>
    public ZabbixSearch<TRecord> Contains(string text) => Conditions.Search<TRecord>(WireName, SearchKind.Contains, text);

    /// <summary>The field starts with <paramref name="text"/>, ignoring case: <c>startSearch</c>.</summary>
    public ZabbixSearch<TRecord> StartsWith(string text) => Conditions.Search<TRecord>(WireName, SearchKind.StartsWith, text);

    /// <summary>The whole field matches <paramref name="pattern"/>, where <c>*</c> is any text: <c>searchWildcardsEnabled</c>.</summary>
    public ZabbixSearch<TRecord> Like(string pattern) => Conditions.Search<TRecord>(WireName, SearchKind.Like, pattern);
}

/// <summary>A text field a get can search but not filter by: <see cref="Contains"/> and its kin, and no <c>==</c>.</summary>
public sealed class ZabbixSearchField<TRecord>
{
    internal ZabbixSearchField(string wireName) => WireName = wireName;

    internal string WireName { get; }

    /// <inheritdoc cref="ZabbixTextField{TRecord}.Contains"/>
    public ZabbixSearch<TRecord> Contains(string text) => Conditions.Search<TRecord>(WireName, SearchKind.Contains, text);

    /// <inheritdoc cref="ZabbixTextField{TRecord}.StartsWith"/>
    public ZabbixSearch<TRecord> StartsWith(string text) => Conditions.Search<TRecord>(WireName, SearchKind.StartsWith, text);

    /// <inheritdoc cref="ZabbixTextField{TRecord}.Like"/>
    public ZabbixSearch<TRecord> Like(string pattern) => Conditions.Search<TRecord>(WireName, SearchKind.Like, pattern);

    [Obsolete("Zabbix can search this field but not filter by it: use Contains, StartsWith or Like.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator ==(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException();

    [Obsolete("Zabbix can search this field but not filter by it: use !field.Contains(...).", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException();
}
#pragma warning restore CS0660, CS0661

/// <summary>A field a get can sort by: <c>sortfield</c>.</summary>
public readonly record struct ZabbixSortField<TRecord>(string WireName);

/// <summary>Builds and combines conditions, refusing at once what the grammar can't send.</summary>
internal static class Conditions
{
    public static ZabbixFilter<T> In<T, TValue>(string field, TValue[] values) where TValue : notnull
    {
        // dbFilter skips an empty value (zbx_empty), so "" would match every record: refuse it rather than send it
        if (values.Any(v => v is string { Length: 0 }))
            throw new ArgumentException($"Zabbix ignores an empty value in a filter, so '{field} == \"\"' would match every record.", nameof(values));
        return new()
        {
            Filter = { [field] = [.. values.Select(Wire)] },
            Unsatisfiable = values.Length == 0,
        };
    }

    public static ZabbixSearch<T> Search<T>(string field, SearchKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new() { Search = { (field, kind, text) } };
    }

    public static ZabbixFilter<T> OrFilters<T>(ZabbixFilter<T> left, ZabbixFilter<T> right)
    {
        if (left.Unsatisfiable) return right;
        if (right.Unsatisfiable) return left;
        var merged = Copy(left.Filter);
        foreach ((string field, HashSet<object> values) in right.Filter)
            if (merged.TryGetValue(field, out HashSet<object>? existing)) existing.UnionWith(values); else merged[field] = [.. values];
        // one field ORed with itself is one IN; two fields need searchByAny
        return new() { Filter = merged, FilterGlue = merged.Count > 1 ? Glue.Any : Glue.None };
    }

    public static ZabbixSearch<T> OrSearches<T>(ZabbixSearch<T> left, ZabbixSearch<T> right)
    {
        if (left.Excluded != right.Excluded)
            throw new ArgumentException("Zabbix negates every search of a get or none (excludeSearch): '!a || b' can't be sent.");
        Require(left.SearchGlue, Glue.Any, "search");
        Require(right.SearchGlue, Glue.Any, "search");
        return new() { Search = [.. left.Search, .. right.Search], SearchGlue = Glue.Any, Excluded = left.Excluded };
    }

    public static ZabbixSearch<T> Not<T>(ZabbixSearch<T> search)
        // NOT applies per pattern, so De Morgan flips the glue: !(a || b) is !a && !b
        => new()
        {
            Search = search.Search,
            Excluded = !search.Excluded,
            SearchGlue = search.SearchGlue switch { Glue.Any => Glue.All, Glue.All => Glue.Any, _ => Glue.None },
        };

    public static ZabbixCondition<T> And<T>(ZabbixCondition<T> left, ZabbixCondition<T> right)
    {
        // filter: AND of the two groups, one field's values intersecting
        Dictionary<string, HashSet<object>> filter;
        Glue filterGlue;
        bool unsatisfiable = left.Unsatisfiable || right.Unsatisfiable;
        if (left.Filter.Count == 0 || right.Filter.Count == 0)
        {
            (filter, filterGlue) = left.Filter.Count == 0 ? (right.Filter, right.FilterGlue) : (left.Filter, left.FilterGlue);
        }
        else
        {
            Require(left.FilterGlue, Glue.All, "filter");
            Require(right.FilterGlue, Glue.All, "filter");
            filter = Copy(left.Filter);
            foreach ((string field, HashSet<object> values) in right.Filter)
            {
                if (filter.TryGetValue(field, out HashSet<object>? existing)) existing.IntersectWith(values); else filter[field] = [.. values];
                unsatisfiable |= filter[field].Count == 0;
            }
            filterGlue = filter.Count > 1 ? Glue.All : Glue.None;
        }

        // search: AND of the two groups; patterns on one field are an array Zabbix joins with the same glue
        List<(string, SearchKind, string)> search;
        Glue searchGlue;
        bool excluded;
        if (left.Search.Count == 0 || right.Search.Count == 0)
        {
            ZabbixCondition<T> only = left.Search.Count == 0 ? right : left;
            (search, searchGlue, excluded) = (only.Search, only.SearchGlue, only.Excluded);
        }
        else
        {
            if (left.Excluded != right.Excluded)
                throw new ArgumentException("Zabbix negates every search of a get or none (excludeSearch): 'a && !b' can't be sent.");
            Require(left.SearchGlue, Glue.All, "search");
            Require(right.SearchGlue, Glue.All, "search");
            (search, searchGlue, excluded) = ([.. left.Search, .. right.Search], Glue.All, left.Excluded);
        }

        var tags = new Dictionary<string, TagGroup>(left.Tags, StringComparer.Ordinal);
        foreach ((string wire, TagGroup group) in right.Tags)
            tags[wire] = tags.TryGetValue(wire, out TagGroup? had) ? TagGroup.Join(had, group, Glue.All) : group;

        return new()
        {
            Filter = filter, FilterGlue = filterGlue, Search = search, SearchGlue = searchGlue, Excluded = excluded,
            Unsatisfiable = unsatisfiable, Params = ParamBag.And(left.Params, right.Params), Tags = tags,
        };
    }

    private static void Require(Glue actual, Glue wanted, string group)
    {
        if (actual != Glue.None && actual != wanted)
            throw new ArgumentException($"Zabbix joins a get's {group} with one AND or one OR (searchByAny), not both: '(a || b) && c' over the same {group} can't be sent.");
    }

    private static Dictionary<string, HashSet<object>> Copy(Dictionary<string, HashSet<object>> source)
        => source.ToDictionary(p => p.Key, p => new HashSet<object>(p.Value), StringComparer.Ordinal);

    // enums go as their numbers, ids as text (stand-in for ZabbixFieldValue)
    private static object Wire<TValue>(TValue value) where TValue : notnull
        => value is Enum e ? Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture) : value is ulong id ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : value;
}
