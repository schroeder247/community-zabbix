// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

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
    /// <param name="left">The search on the left.</param>
    /// <param name="right">The search on the right.</param>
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
    /// <param name="condition">The search to negate.</param>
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
