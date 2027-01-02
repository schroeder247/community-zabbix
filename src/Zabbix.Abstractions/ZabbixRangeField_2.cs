// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

// == builds a condition, and a field is never compared, so the type defines no Equals (CS0660, CS0661).
#pragma warning disable CS0660, CS0661
/// <summary>
/// Represents a range a get takes as two parameters (<c>time_from</c> and <c>time_till</c>, <c>eventid_from</c> and
/// <c>eventid_till</c>). Every comparison compiles, and each is sent exactly, whatever the service's own bounds are:
/// <c>alert.get</c>'s are strict, <c>event.get</c>'s inclusive, the APM gets' half-open. A bound between two whole
/// units the server compares (seconds, ids, a duration's ticks) rounds the way that keeps the comparison true.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Between is the named form of a pair.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixRangeField<TRecord, TValue>
    where TValue : notnull
{
    private readonly ZabbixRangeBound? _from;
    private readonly ZabbixRangeBound? _till;
    private readonly bool _ticks;

    internal ZabbixRangeField(string? fromWire, bool fromInclusive, string? tillWire, bool tillInclusive, bool ticks = false)
    {
        (string, string)? pair = fromWire is not null && tillWire is not null ? (fromWire, tillWire) : null;
        _from = fromWire is null ? null : new(fromWire, fromInclusive, pair);
        _till = tillWire is null ? null : new(tillWire, tillInclusive, pair);
        _ticks = ticks;
    }

    /// <summary>The field is at least <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes no lower bound for this field.</exception>
    public static ZabbixCondition<TRecord> operator >=(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Lower(field.Whole(value).Ceiling));
    }

    /// <summary>The field is above <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes no lower bound for this field.</exception>
    public static ZabbixCondition<TRecord> operator >(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Lower(field.Whole(value).Floor + 1));
    }

    /// <summary>The field is at most <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes no upper bound for this field.</exception>
    public static ZabbixCondition<TRecord> operator <=(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Upper(field.Whole(value).Floor));
    }

    /// <summary>The field is below <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes no upper bound for this field.</exception>
    public static ZabbixCondition<TRecord> operator <(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Upper(field.Whole(value).Ceiling - 1));
    }

    /// <summary>The field is exactly <paramref name="value"/>: both bounds.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes only one of the two bounds for this field.</exception>
    public static ZabbixCondition<TRecord> operator ==(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Between(value, value);
    }

    /// <summary>Unsupported: a range can't exclude one value.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.RangeNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixRangeField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.RangeNotEqual);

    /// <summary>The field is in <c>[from, till]</c>, both ends included.</summary>
    /// <param name="from">The lowest value.</param>
    /// <param name="till">The highest value.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="from"/> or <paramref name="till"/> is an id above the largest one Zabbix stores.</exception>
    /// <exception cref="NotSupportedException">The get takes only one of the two bounds for this field.</exception>
    public ZabbixCondition<TRecord> Between(TValue from, TValue till)
        => new(ZabbixConditionState.And(Lower(Whole(from).Ceiling), Upper(Whole(till).Floor)));

    // A duration the server compares in nanoseconds (the APM gets') is whole in .NET's own unit, as the record's member
    // holds it; every other bound is whole in the server's: seconds, ids.
    private (long Floor, long Ceiling) Whole(TValue value) => _ticks && value is TimeSpan span ? (span.Ticks, span.Ticks) : ZabbixQueryValues.Whole(value);

    // the lowest whole value the field may hold, sent as the service's own bound: v for >=, v - 1 for >
    private ZabbixConditionState Lower(long lowest) => _from is { } from
        ? ZabbixConditionState.Bound(from, lowest, lower: true)
        : throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);

    private ZabbixConditionState Upper(long highest) => _till is { } till
        ? ZabbixConditionState.Bound(till, highest, lower: false)
        : throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);
}
#pragma warning restore CS0660, CS0661
