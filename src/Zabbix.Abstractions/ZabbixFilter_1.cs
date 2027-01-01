// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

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
    /// <param name="left">The filter on the left.</param>
    /// <param name="right">The filter on the right.</param>
    /// <returns>The two, ORed.</returns>
    /// <exception cref="ArgumentException">One side ANDs filters on different fields: Zabbix joins a get's filters with one AND or one OR.</exception>
    public static ZabbixFilter<TRecord> operator |(ZabbixFilter<TRecord> left, ZabbixFilter<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.OrFilters(left.State, right.State));
    }

    /// <summary>Unsupported: Zabbix's filter has no negation.</summary>
    /// <param name="condition">The filter to negate.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.FilterNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !(ZabbixFilter<TRecord> condition) => throw new NotSupportedException(ZabbixQueryMessages.FilterNot);

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_True"/>
    public static bool operator true(ZabbixFilter<TRecord> condition) => false;

    /// <inheritdoc cref="ZabbixCondition{TRecord}.op_False"/>
    public static bool operator false(ZabbixFilter<TRecord> condition) => false;
}
