// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

/// <summary>
/// Represents a condition a <c>.get</c> can send, which a typed query's <c>Where</c> returns (ADR 0032): the result of
/// <c>&amp;&amp;</c>. Two conditions AND together; only two filters (<see cref="ZabbixFilter{TRecord}"/>), two searches
/// (<see cref="ZabbixSearch{TRecord}"/>) or two tag conditions (<see cref="ZabbixTagCondition{TRecord}"/>) OR together,
/// because Zabbix ANDs every other part of a get with the rest.
/// </summary>
/// <remarks>
/// A condition is never short-circuited: both sides of <c>&amp;&amp;</c> and <c>||</c> are always built, and
/// <c>operator true</c> and <c>operator false</c> exist only so that C# binds them. A shape the operators accept but one
/// get can't send (an OR beside an AND over the same part) throws <see cref="ArgumentException"/> where the query's
/// <c>Where</c> is called, before any request.
/// </remarks>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); a named And or Or would be a second spelling of a condition nobody calls.")]
public class ZabbixCondition<TRecord>
{
    internal ZabbixCondition(ZabbixConditionState state) => State = state;

    /// <summary>Gets what the condition sends.</summary>
    internal ZabbixConditionState State { get; }

    /// <summary>Both conditions hold: <c>filter</c> fields and <c>search</c> patterns AND together, and so does every other part.</summary>
    /// <param name="left">A condition.</param>
    /// <param name="right">Another condition.</param>
    /// <returns>The two, ANDed.</returns>
    /// <exception cref="ArgumentException">The two can't be sent as one get (see the remarks).</exception>
    public static ZabbixCondition<TRecord> operator &(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.And(left.State, right.State));
    }

    /// <summary>Unsupported: Zabbix ANDs the parts of a get with each other, and only a part ORs within itself.</summary>
    /// <param name="left">A condition.</param>
    /// <param name="right">Another condition.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.MixedOr, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator |(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right) => throw new NotSupportedException(ZabbixQueryMessages.MixedOr);

    /// <summary>Never true: the right side of <c>||</c> is always built.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns><see langword="false"/>.</returns>
    public static bool operator true(ZabbixCondition<TRecord> condition) => false;

    /// <summary>Never false: the right side of <c>&amp;&amp;</c> is always built.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns><see langword="false"/>.</returns>
    public static bool operator false(ZabbixCondition<TRecord> condition) => false;

    /// <inheritdoc/>
    public override string ToString() => State.ToString();
}

/// <summary>
/// Represents a condition on a get's <c>filter</c> alone: a field equal to a value, or to one of several. Filters OR with
/// each other: one field's values merge into one IN, two fields send <c>searchByAny</c>.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
public sealed class ZabbixFilter<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixFilter(ZabbixConditionState state)
        : base(state)
    {
    }

    /// <summary>Either filter holds: one field's values merge into one IN; two fields send <c>searchByAny</c>.</summary>
    /// <param name="left">A filter.</param>
    /// <param name="right">Another filter.</param>
    /// <returns>The two, ORed.</returns>
    public static ZabbixFilter<TRecord> operator |(ZabbixFilter<TRecord> left, ZabbixFilter<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.OrFilters(left.State, right.State));
    }

    /// <summary>Unsupported: Zabbix's filter has no negation.</summary>
    /// <param name="condition">The filter.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.FilterNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !(ZabbixFilter<TRecord> condition) => throw new NotSupportedException(ZabbixQueryMessages.FilterNot);

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixFilter<TRecord> condition) => false;

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixFilter<TRecord> condition) => false;
}

/// <summary>
/// Represents a condition on a get's <c>search</c> alone: text a field contains, starts with or matches. Searches OR with
/// each other (<c>searchByAny</c>) and negate (<c>excludeSearch</c>).
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
public sealed class ZabbixSearch<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixSearch(ZabbixConditionState state)
        : base(state)
    {
    }

    /// <summary>Either search holds: <c>searchByAny</c>.</summary>
    /// <param name="left">A search.</param>
    /// <param name="right">Another search.</param>
    /// <returns>The two, ORed.</returns>
    /// <exception cref="ArgumentException">One side is negated and the other isn't: Zabbix negates every pattern of a get or none.</exception>
    public static ZabbixSearch<TRecord> operator |(ZabbixSearch<TRecord> left, ZabbixSearch<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.OrSearches(left.State, right.State));
    }

    /// <summary>The field doesn't match: <c>excludeSearch</c>, which Zabbix applies to every pattern of the get, so
    /// <c>!(a || b)</c> sends <c>!a &amp;&amp; !b</c>.</summary>
    /// <param name="condition">The search.</param>
    /// <returns>The search, negated.</returns>
    public static ZabbixSearch<TRecord> operator !(ZabbixSearch<TRecord> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return new(ZabbixConditionState.Not(condition.State));
    }

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixSearch<TRecord> condition) => false;

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixSearch<TRecord> condition) => false;
}

/// <summary>
/// Represents conditions on a get's tags (<c>tags</c>, <c>problem_tags</c>, <c>service_tags</c>): they AND and OR among
/// themselves, in the shapes Zabbix's tag filter has, and AND with the rest of the get.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
public sealed class ZabbixTagCondition<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixTagCondition(ZabbixConditionState state)
        : base(state)
    {
    }

    /// <summary>Either tag condition holds: one tag's conditions OR within <c>evaltype</c> And/Or; different tags send Or.</summary>
    /// <param name="left">A tag condition.</param>
    /// <param name="right">Another tag condition.</param>
    /// <returns>The two, ORed.</returns>
    /// <exception cref="ArgumentException">Zabbix's tag filter can't OR the two (a negative condition, or an AND inside).</exception>
    public static ZabbixTagCondition<TRecord> operator |(ZabbixTagCondition<TRecord> left, ZabbixTagCondition<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.JoinTags(left.State, right.State, any: true));
    }

    /// <summary>Both tag conditions hold: different tags, or one tag's negative conditions.</summary>
    /// <param name="left">A tag condition.</param>
    /// <param name="right">Another tag condition.</param>
    /// <returns>The two, ANDed.</returns>
    /// <exception cref="ArgumentException">Zabbix's tag filter can't AND the two (what one tag has or matches ORs).</exception>
    public static ZabbixTagCondition<TRecord> operator &(ZabbixTagCondition<TRecord> left, ZabbixTagCondition<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.JoinTags(left.State, right.State, any: false));
    }

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixTagCondition<TRecord> condition) => false;

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixTagCondition<TRecord> condition) => false;
}

/// <summary>The compiler's messages for what a get can't send, one text each, so a test can match them.</summary>
internal static class ZabbixQueryMessages
{
    public const string MixedOr = "Zabbix ANDs the parts of a get (filter, search, tags, ranges, lists, flags): '||' joins two filters (==, In), two searches (Contains, StartsWith, Like) or two tag conditions, never two different parts, and never a group built with '&&'.";

    public const string FilterNot = "Zabbix's filter has no 'not': list the values you want with In(...), or search with !field.Contains(...).";

    public const string FilterNotEqual = "Zabbix's filter has no 'not equal': list the values you want with In(...).";

    public const string FilterOrder = "Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().";

    public const string SearchOnly = "Zabbix can search this field but not filter by it: use Contains, StartsWith or Like.";

    public const string SearchOnlyNot = "Zabbix can search this field but not filter by it: use !field.Contains(...).";

    public const string RangeNotEqual = "A range parameter can't exclude one value: use < and > in two queries.";

    public const string LowerBoundOnly = "Zabbix takes only a lower bound for this parameter: use >= or >.";

    public const string ListNotIn = "Zabbix's list parameters have no 'not in'.";

    public const string ValueNotEqual = "Zabbix takes one value for this parameter, and no 'not equal'.";

    public const string FlagNot = "Zabbix has no 'without' for this flag: sending false is read as true, or ignored.";

    public const string Skip = "Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take.";
}
