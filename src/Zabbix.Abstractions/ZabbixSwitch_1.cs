// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

// == builds a condition, and a field is never compared, so the type defines no Equals (CS0660, CS0661).
#pragma warning disable CS0660, CS0661
/// <summary>A switch Zabbix reads both ways (<c>templated</c>, <c>acknowledged</c>, <c>suppressed</c>): on, or <c>!</c> off.</summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Is is their named form.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a switch is never compared.")]
public sealed class ZabbixSwitch<TRecord>
{
    private readonly string _wire;

    internal ZabbixSwitch(string wire) => _wire = wire;

    /// <summary>The switch on: the parameter sent as <c>true</c>.</summary>
    /// <param name="value">The switch to state.</param>
    /// <returns>The condition.</returns>
    public static implicit operator ZabbixCondition<TRecord>(ZabbixSwitch<TRecord> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(true);
    }

    /// <summary>The switch off: the parameter sent as <c>false</c>.</summary>
    /// <param name="value">The switch to state.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator !(ZabbixSwitch<TRecord> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(false);
    }

    /// <summary>The switch is <paramref name="on"/>.</summary>
    /// <param name="value">The switch to state.</param>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixSwitch<TRecord> value, bool on)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(on);
    }

    /// <summary>The switch isn't <paramref name="on"/>.</summary>
    /// <param name="value">The switch to state.</param>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator !=(ZabbixSwitch<TRecord> value, bool on)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(!on);
    }

    /// <summary>The switch is <paramref name="on"/>: the parameter sent as it.</summary>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> Is(bool on) => new(ZabbixConditionState.Value(_wire, on));
}
#pragma warning restore CS0660, CS0661
