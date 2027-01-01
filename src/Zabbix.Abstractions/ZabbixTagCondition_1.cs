// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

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
    /// <param name="left">The tag condition on the left.</param>
    /// <param name="right">The tag condition on the right.</param>
    /// <returns>The two, ORed.</returns>
    /// <exception cref="ArgumentException">Zabbix's tag filter can't OR the two (a negative condition, or an AND inside).</exception>
    public static ZabbixTagCondition<TRecord> operator |(ZabbixTagCondition<TRecord> left, ZabbixTagCondition<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.JoinTags(left.State, right.State, any: true));
    }

    /// <summary>Both tag conditions hold: different tags, or one tag's negative conditions.</summary>
    /// <param name="left">The tag condition on the left.</param>
    /// <param name="right">The tag condition on the right.</param>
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
