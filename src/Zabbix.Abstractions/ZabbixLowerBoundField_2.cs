// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

/// <summary>
/// Represents a parameter that takes only a lower bound (<c>trigger.get</c>'s <c>min_severity</c>): <c>&gt;=</c> and
/// <c>&gt;</c>, and nothing else.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
public sealed class ZabbixLowerBoundField<TRecord, TValue>
    where TValue : notnull
{
    private readonly ZabbixRangeBound _from;

    internal ZabbixLowerBoundField(string wire, bool inclusive) => _from = new(wire, inclusive, null);

    /// <summary>The field is at least <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator >=(ZabbixLowerBoundField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(ZabbixConditionState.Bound(field._from, ZabbixQueryValues.Whole(value).Ceiling, lower: true));
    }

    /// <summary>The field is above <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator >(ZabbixLowerBoundField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(ZabbixConditionState.Bound(field._from, ZabbixQueryValues.Whole(value).Floor + 1, lower: true));
    }

    /// <summary>Unsupported: Zabbix takes only a lower bound for this parameter.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.LowerBoundOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator <=(ZabbixLowerBoundField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);

    /// <inheritdoc cref="op_LessThanOrEqual"/>
    [Obsolete(ZabbixQueryMessages.LowerBoundOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator <(ZabbixLowerBoundField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);
}
