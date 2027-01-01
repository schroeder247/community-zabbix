// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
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
    /// <param name="left">The condition on the left.</param>
    /// <param name="right">The condition on the right.</param>
    /// <returns>The two, ANDed.</returns>
    /// <exception cref="ArgumentException">The two can't be sent as one get (see the remarks).</exception>
    public static ZabbixCondition<TRecord> operator &(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(ZabbixConditionState.And(left.State, right.State));
    }

    /// <summary>Unsupported: Zabbix ANDs the parts of a get with each other, and only a part ORs within itself.</summary>
    /// <param name="left">The condition on the left.</param>
    /// <param name="right">The condition on the right.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.MixedOr, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator |(ZabbixCondition<TRecord> left, ZabbixCondition<TRecord> right) => throw new NotSupportedException(ZabbixQueryMessages.MixedOr);

    /// <summary>Never true: the right side of <c>||</c> is always built.</summary>
    /// <param name="condition">The condition C# tests.</param>
    /// <returns><see langword="false"/>.</returns>
    public static bool operator true(ZabbixCondition<TRecord> condition) => false;

    /// <summary>Never false: the right side of <c>&amp;&amp;</c> is always built.</summary>
    /// <param name="condition">The condition C# tests.</param>
    /// <returns><see langword="false"/>.</returns>
    public static bool operator false(ZabbixCondition<TRecord> condition) => false;

    /// <inheritdoc/>
    public override string ToString() => State.ToString();
}
