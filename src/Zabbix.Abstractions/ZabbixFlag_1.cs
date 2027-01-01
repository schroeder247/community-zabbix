// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

/// <summary>
/// Represents a flag Zabbix reads only as "on" (<c>with_items</c>, <c>monitored_hosts</c>): most test the parameter for
/// null, so <c>false</c> acts as <c>true</c>; the rest ignore <c>false</c>. So the flag is a condition by itself, and
/// <c>!</c> doesn't compile.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The conversion is the flag's only use; ToCondition is its named form.")]
public sealed class ZabbixFlag<TRecord>
{
    private readonly string _wire;

    internal ZabbixFlag(string wire) => _wire = wire;

    /// <summary>The flag as a condition: the parameter sent as <c>true</c>.</summary>
    /// <param name="flag">The flag to state.</param>
    /// <returns>The condition.</returns>
    public static implicit operator ZabbixCondition<TRecord>(ZabbixFlag<TRecord> flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return flag.ToCondition();
    }

    /// <summary>Unsupported: Zabbix has no "without" for this flag.</summary>
    /// <param name="flag">The flag to state.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    [Obsolete(ZabbixQueryMessages.FlagNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !(ZabbixFlag<TRecord> flag) => throw new NotSupportedException(ZabbixQueryMessages.FlagNot);

    /// <summary>The flag as a condition: the parameter sent as <c>true</c>.</summary>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> ToCondition() => new(ZabbixConditionState.Value(_wire, true));
}
