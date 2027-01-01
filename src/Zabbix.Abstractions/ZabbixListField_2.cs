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
/// Represents a list parameter: the record belongs to one of the values (<c>groupids</c>, <c>severities</c>,
/// <c>traceids</c>). Two conditions on one list intersect; no value left matches nothing, and the query makes no call.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The list's element type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); In is the named form of ==.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixListField<TRecord, TValue>
    where TValue : notnull
{
    private readonly string _wire;

    internal ZabbixListField(string wire) => _wire = wire;

    /// <summary>The record belongs to <paramref name="value"/>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixListField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.In(value);
    }

    /// <summary>Unsupported: Zabbix's list parameters have no "not in".</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.ListNotIn, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixListField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.ListNotIn);

    /// <summary>The record belongs to one of <paramref name="values"/>.</summary>
    /// <param name="values">The values to match.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> In(params ReadOnlySpan<TValue> values)
        => new(ZabbixConditionState.List(_wire, [.. values]));

    /// <inheritdoc cref="In(ReadOnlySpan{TValue})"/>
    public ZabbixCondition<TRecord> In(IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return In([.. values]);
    }
}
#pragma warning restore CS0660, CS0661
