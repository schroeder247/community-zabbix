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
/// Represents a field a get can filter by: equal to a value, or <see cref="In(ReadOnlySpan{TValue})"/> a list. Nothing else compiles,
/// because Zabbix's <c>filter</c> is IN and nothing else (<c>CApiService::dbFilter</c>).
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type, as the record types it.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); In is the named form of ==.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixFilterField<TRecord, TValue>
    where TValue : notnull
{
    internal ZabbixFilterField(string wireName) => WireName = wireName;

    /// <summary>Gets the field's wire name.</summary>
    public string WireName { get; }

    /// <summary>The field holds <paramref name="value"/>: <c>filter: { field: [value] }</c>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">The value is the empty text, which Zabbix 7.0 skips, so it would match every record.</exception>
    public static ZabbixFilter<TRecord> operator ==(ZabbixFilterField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.In(value);
    }

    /// <summary>Unsupported: Zabbix's filter has no "not equal".</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.FilterNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterNotEqual);

    /// <summary>Unsupported: Zabbix's filter compares for equality only.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <summary>The field holds one of <paramref name="values"/>: <c>filter: { field: [values] }</c>. No value matches
    /// nothing, and the query then makes no call.</summary>
    /// <param name="values">The values to match.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">A value is the empty text, which Zabbix 7.0 skips, so it would match every record.</exception>
    public ZabbixFilter<TRecord> In(params ReadOnlySpan<TValue> values)
        => new(ZabbixConditionState.In(WireName, [.. values]));

    /// <inheritdoc cref="In(ReadOnlySpan{TValue})"/>
    public ZabbixFilter<TRecord> In(IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return In([.. values]);
    }

    /// <summary>Returns the field's wire name.</summary>
    /// <returns>The wire name.</returns>
    public override string ToString() => WireName;
}
#pragma warning restore CS0660, CS0661
