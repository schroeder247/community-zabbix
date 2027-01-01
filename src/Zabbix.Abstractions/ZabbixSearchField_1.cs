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
/// Represents a field a get can search but not filter by: <see cref="Contains"/> and its kin, and no <c>==</c>. A search
/// ignores case, as Zabbix compares upper case.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators exist only to explain, at compile time, what Zabbix can't do.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== is refused at compile time; a field is never compared.")]
public sealed class ZabbixSearchField<TRecord>
{
    internal ZabbixSearchField(string wireName) => WireName = wireName;

    /// <summary>Gets the field's wire name.</summary>
    public string WireName { get; }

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

    /// <summary>Unsupported: the get can search this field but not filter by it.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.SearchOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator ==(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException(ZabbixQueryMessages.SearchOnly);

    /// <summary>Unsupported: the get can search this field but not filter by it.</summary>
    /// <param name="field">The field to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.SearchOnlyNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException(ZabbixQueryMessages.SearchOnlyNot);

    /// <summary>Returns the field's wire name.</summary>
    /// <returns>The wire name.</returns>
    public override string ToString() => WireName;
}
#pragma warning restore CS0660, CS0661
