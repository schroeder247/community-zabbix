// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// One field of a method's request or get parameters that not every version of the server takes (generated into the
/// field table behind <see cref="ZabbixApiMethods.TryGetField"/>): a get option newer than its get, or gone from it, and a
/// request field a version refuses (its validator no longer lists it and refuses what it does not list, no
/// <c>API_ALLOW_UNEXPECTED</c>), with the field that took its place, as the source names it.
/// </summary>
public sealed record ZabbixApiField
{
    /// <summary>Gets the API method, as Zabbix routes it.</summary>
    public required ZabbixApiMethod Method { get; init; }

    /// <summary>Gets the wire field.</summary>
    public required string Field { get; init; }

    /// <summary>Gets the first version that takes it.</summary>
    public required Version Since { get; init; }

    /// <summary>Gets the first version that no longer takes it, or null.</summary>
    public Version? RemovedIn { get; init; }

    /// <summary>Gets the field to send instead: the rule's own <c>'replacement'</c>, or the field the older service converted it into (<c>hostids</c> → <c>hosts</c>, <c>CMaintenance.php</c> 7.0:329).</summary>
    public string? Replacement { get; init; }
}
