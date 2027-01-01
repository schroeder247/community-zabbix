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
/// Represents a field a get can both filter by (<c>==</c>, <see cref="In(ReadOnlySpan{TValue})"/>) and search (<see cref="Contains"/>,
/// <see cref="StartsWith"/>, <see cref="Like"/>). A search ignores case, as Zabbix compares upper case.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type, as the record types it; a search matches its text.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); In is the named form of ==.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixTextField<TRecord, TValue>
    where TValue : notnull
{
    internal ZabbixTextField(string wireName) => WireName = wireName;

    /// <summary>Gets the field's wire name.</summary>
    public string WireName { get; }

    /// <summary>The field holds <paramref name="value"/>: <c>filter: { field: [value] }</c>.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">The value is the empty text, which Zabbix 7.0 skips, so it would match every record.</exception>
    public static ZabbixFilter<TRecord> operator ==(ZabbixTextField<TRecord, TValue> field, TValue value)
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
    public static ZabbixFilter<TRecord> operator !=(ZabbixTextField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterNotEqual);

    /// <summary>Unsupported: Zabbix's filter compares for equality only.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <(ZabbixTextField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >(ZabbixTextField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <=(ZabbixTextField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >=(ZabbixTextField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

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

    /// <summary>The field contains <paramref name="text"/>, ignoring case: <c>search</c>.</summary>
    /// <param name="text">The text to look for.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> Contains(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Contains, text));

    /// <summary>The field starts with <paramref name="text"/>, ignoring case: <c>startSearch</c>.</summary>
    /// <param name="text">The text to look for.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> StartsWith(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.StartsWith, text));

    /// <summary>The whole field matches <paramref name="wildcard"/>, where <c>*</c> stands for any text, ignoring case:
    /// <c>searchWildcardsEnabled</c>. Zabbix has no escape for <c>*</c>.</summary>
    /// <param name="wildcard">The text to match, where <c>*</c> stands for any run of characters.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> Like(string wildcard) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Like, wildcard));

    /// <summary>Returns the field's wire name.</summary>
    /// <returns>The wire name.</returns>
    public override string ToString() => WireName;
}
#pragma warning restore CS0660, CS0661
