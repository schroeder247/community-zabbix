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
/// Represents an id a get takes both as a range and as a list: an event's (<c>eventid_from</c>, <c>eventid_till</c> and
/// <c>eventids</c>). It has every comparison of a range, and <c>In</c> for several ids.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The id's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Between is the named form of a pair.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixIdRangeField<TRecord, TValue>
    where TValue : notnull
{
    private readonly ZabbixRangeField<TRecord, TValue> _range;
    private readonly string _list;

    internal ZabbixIdRangeField(string fromWire, bool fromInclusive, string tillWire, bool tillInclusive, string list)
        => (_range, _list) = (new(fromWire, fromInclusive, tillWire, tillInclusive), list);

    /// <summary>The id is at least <paramref name="value"/>.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator >=(ZabbixIdRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field._range >= value;
    }

    /// <summary>The id is above <paramref name="value"/>.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator >(ZabbixIdRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field._range > value;
    }

    /// <summary>The id is at most <paramref name="value"/>.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator <=(ZabbixIdRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field._range <= value;
    }

    /// <summary>The id is below <paramref name="value"/>.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is above the largest one Zabbix stores.</exception>
    public static ZabbixCondition<TRecord> operator <(ZabbixIdRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field._range < value;
    }

    /// <summary>The id is exactly <paramref name="value"/>, sent as the list of one.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixIdRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.In(value);
    }

    /// <summary>Unsupported: a range can't exclude one value.</summary>
    /// <param name="field">The id to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.RangeNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixIdRangeField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.RangeNotEqual);

    /// <summary>The id is in <c>[from, till]</c>, both ends included.</summary>
    /// <param name="from">The lowest value.</param>
    /// <param name="till">The highest value.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="from"/> or <paramref name="till"/> is above the largest one Zabbix stores.</exception>
    public ZabbixCondition<TRecord> Between(TValue from, TValue till)
        => _range.Between(from, till);

    /// <summary>The id is any of <paramref name="values"/>; none of them matches nothing.</summary>
    /// <param name="values">The ids to match.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> In(params ReadOnlySpan<TValue> values) => new(ZabbixConditionState.List(_list, [.. values]));

    /// <summary>The id is any of <paramref name="values"/>; none of them matches nothing.</summary>
    /// <param name="values">The ids to match.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    public ZabbixCondition<TRecord> In(IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return In([.. values]);
    }
}
#pragma warning restore CS0660, CS0661
